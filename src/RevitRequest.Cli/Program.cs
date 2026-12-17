using RevitRequest.Cli;
using RevitRequest.Core;
using RevitRequest.Shared;

const string Usage = """
RevitRequest — batch IFC / NWC / PDF / DWG / Excel from .rvt files using your installed Revit in the background.

USAGE
  revitrequest info    <file.rvt|folder>...                 Revit version & worksharing (no Revit needed)
  revitrequest export  <file.rvt|folder>... [options]       Run exports in a hidden Revit session
  revitrequest query   <model.elements.json> [options]      Filter an exported element list (no Revit needed)
  revitrequest sheets  <file.rvt|folder>... [--refresh]     List sheets & sheet sets (cached; reads with Revit if needed)
  revitrequest revcode <file.rvt|folder>... --script <file.cs> [--save-copy] [--out dir]
                                                            Run your own C# on each model (see RevCode below)
  revitrequest revcode --check --script <file.cs> [--revit 2025]   Compile only, show errors
  revitrequest install [--revit 2025]                       Register the add-in with Revit
  revitrequest revits                                       List installed Revit versions

EXPORT OPTIONS
  --ifc  --nwc  --pdf  --dwg  --xlsx     What to produce (--all for everything)
  --out <dir>                Output folder (default: ./RevitRequest-output)
  --sheets A101,A2*          Sheets for PDF/DWG (default: all printable sheets; trailing * = prefix)
  --view-set <name>          Use a saved View/Sheet Set instead of --sheets
  --view3d <name>            Limit NWC/IFC to a 3D view (default: whole model)
  --ifc-version IFC4         IFC2x3CV2, IFC4, IFC4RV, IFC4DTV, ... (default: Revit's)
  --dwg-setup <name>         Saved DWG export setup in the model
  --pdf-combine              One combined PDF instead of one per sheet
  --categories Walls,Doors   Categories for --xlsx (default: all model categories)
  --no-type-params           Don't include type parameters in --xlsx
  --revit 2025               Force a Revit version (default: file's version, or next newer installed)
  --timeout 120              Minutes per Revit session before giving up (default: 120)
  --keep-revit-open          Leave Revit running after the job (debugging)

QUERY OPTIONS
  --category Doors           Repeatable / comma separated
  --where "Level=Level 1"    Repeatable, all must match. Operators: =  !=  ~(contains)  >  <  ?(has value)
                             Type parameters are named "Type: <name>", e.g. --where "Type: Fire Rating=60"
  --columns Mark,Level       Columns to output (default: all)
  --xlsx <file>              Save result to Excel (otherwise prints a table)
  --limit 50                 Rows to print (default: 50)

REVCODE
  Write plain statements using `doc` (Revit Document) and `ctx`, or full classes with
  `public static void Run(Document doc, RevCodeContext ctx)`. Common usings are added for you.
    ctx.WriteLine("text")                         -> log + <model>.revcode.txt
    ctx.Table("Rooms", "Number", "Name").AddRow(r.Number, r.Name)   -> <model>.revcode.xlsx
  Changes are discarded unless --save-copy (writes <model>_RevCode.rvt; originals are never overwritten).
  Export flags (--pdf, --ifc, ...) can be combined: the script runs first.

EXAMPLES
  revitrequest export "D:\Projects\Tower.rvt" --all --out D:\Exports
  revitrequest export D:\Projects --pdf --dwg --sheets A1*,A2* --pdf-combine
  revitrequest query D:\Exports\Tower\Tower.elements.json --category Doors --where "Type: Fire Rating~60" --xlsx doors.xlsx
""";

try
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { Console.WriteLine(Usage); return 0; }
    var rest = args.Skip(1);
    return args[0].ToLowerInvariant() switch
    {
        "info" => Commands.Info(new Args(rest)),
        "export" => Commands.Export(new Args(rest, "ifc", "nwc", "pdf", "dwg", "xlsx", "all", "pdf-combine", "no-type-params", "keep-revit-open")),
        "query" => Commands.Query(new Args(rest)),
        "sheets" => Commands.Sheets(new Args(rest, "refresh", "keep-revit-open")),
        "revcode" => Commands.RevCode(new Args(rest, "save-copy", "check", "keep-revit-open", "ifc", "nwc", "pdf", "dwg", "xlsx", "pdf-combine")),
        "install" => Commands.Install(new Args(rest)),
        "revits" => Commands.Revits(),
        _ => throw new UsageException($"Unknown command '{args[0]}'. Run 'revitrequest --help'."),
    };
}
catch (UsageException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine("Error: " + ex.Message);
    return 1;
}

static class Commands
{
    public static int Info(Args a)
    {
        var files = ExpandFiles(a.Positional, "*.rvt", "*.rfa", "*.rte");
        foreach (var f in files)
        {
            try
            {
                var i = RvtInfo.Read(f);
                Console.WriteLine($"{f}\n  Revit version : {i.Version?.ToString() ?? "unknown"}{(i.Build != null ? $"  (build {i.Build})" : "")}" +
                                  $"\n  Workshared    : {(i.Workshared is null ? "unknown" : i.Workshared.Value ? "yes" : "no")}" +
                                  (string.IsNullOrEmpty(i.CentralPath) ? "" : $"\n  Central model : {i.CentralPath}") +
                                  (string.IsNullOrEmpty(i.Username) ? "" : $"\n  Last saved by : {i.Username}"));
            }
            catch (Exception ex) { Console.WriteLine($"{f}\n  Could not read: {ex.Message}"); }
        }
        return 0;
    }

    public static int Export(Args a)
    {
        var all = a.Flag("all");
        var req = new ExportRequest
        {
            Files = ExpandFiles(a.Positional, "*.rvt"),
            OutputDirectory = a.Get("out", "RevitRequest-output"),
            RevitVersion = a.Int("revit"),
            Timeout = TimeSpan.FromMinutes(a.Int("timeout") ?? 120),
            Options = new ExportJob
            {
                Ifc = all || a.Flag("ifc"),
                Nwc = all || a.Flag("nwc"),
                Pdf = all || a.Flag("pdf"),
                Dwg = all || a.Flag("dwg"),
                Elements = all || a.Flag("xlsx"),
                Sheets = a.List("sheets"),
                ViewSetName = a.Get("view-set"),
                View3DName = a.Get("view3d"),
                IfcVersion = a.Get("ifc-version"),
                DwgSetupName = a.Get("dwg-setup"),
                PdfCombine = a.Flag("pdf-combine"),
                Categories = a.List("categories"),
                IncludeTypeParameters = !a.Flag("no-type-params"),
                ExitRevitWhenDone = !a.Flag("keep-revit-open"),
            },
        };
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        var summary = ExportService.Run(req, Console.WriteLine, cts.Token);
        Console.WriteLine($"\nDone. Output: {summary.OutputDirectory}");
        return summary.Success ? 0 : 1;
    }

    public static int RevCode(Args a)
    {
        var scriptPath = a.Get("script") ?? throw new UsageException("revcode needs --script <file.cs>.");
        var code = File.ReadAllText(scriptPath);

        if (a.Flag("check"))
        {
            var versions = a.Int("revit") is { } v ? [v] : RevitLauncher.InstalledRevits().Keys.ToList();
            if (versions.Count == 0) throw new InvalidOperationException("No Revit installed to compile against; pass --revit <year>.");
            var ok = true;
            foreach (var ver in versions)
            {
                var r = RevCodeCompiler.Compile(code, ver, Path.Combine(Path.GetTempPath(), "RevitRequest", $"check-{ver}.dll"));
                Console.WriteLine($"Revit {ver}: {(r.Success ? "OK" : "FAILED")}");
                foreach (var d in r.Diagnostics) Console.WriteLine("  " + d);
                ok &= r.Success;
            }
            return ok ? 0 : 1;
        }

        var req = new ExportRequest
        {
            Files = ExpandFiles(a.Positional, "*.rvt"),
            OutputDirectory = a.Get("out", "RevitRequest-output"),
            RevitVersion = a.Int("revit"),
            Timeout = TimeSpan.FromMinutes(a.Int("timeout") ?? 120),
            Script = code,
            Options = new ExportJob
            {
                SaveModifiedCopy = a.Flag("save-copy"),
                ExitRevitWhenDone = !a.Flag("keep-revit-open"),
                Ifc = a.Flag("ifc"), Nwc = a.Flag("nwc"), Pdf = a.Flag("pdf"), Dwg = a.Flag("dwg"), Elements = a.Flag("xlsx"),
                PdfCombine = a.Flag("pdf-combine"), Sheets = a.List("sheets"),
            },
        };
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        var summary = ExportService.Run(req, Console.WriteLine, cts.Token);
        Console.WriteLine($"\nDone. Output: {summary.OutputDirectory}");
        return summary.Success ? 0 : 1;
    }

    public static int Query(Args a)
    {
        if (a.Positional.Count != 1) throw new UsageException("query needs exactly one <model.elements.json>.");
        var set = Json.Read<ModelElements>(a.Positional[0]);
        var rows = ElementQuery.Filter(set.Elements, a.List("category"), a.All("where"));
        var columns = a.List("columns");

        if (a.Get("xlsx") is { } xlsx)
        {
            XlsxWriter.Write(xlsx, rows, set.SourceFile, columns);
            Console.WriteLine($"{rows.Count} element(s) -> {Path.GetFullPath(xlsx)}");
            return 0;
        }

        var cols = columns.Count > 0 ? columns : ["Id", "Category", "Family", "Type", "Level"];
        var limit = a.Int("limit") ?? 50;
        var shown = rows.Take(limit).Select(r => cols.Select(c => ElementQuery.Field(r, c) ?? "").ToArray()).ToList();
        var widths = cols.Select((c, i) => Math.Min(40, Math.Max(c.Length, shown.Select(s => s[i].Length).DefaultIfEmpty(0).Max()))).ToArray();
        string Fit(string s, int w) => (s.Length > w ? s[..(w - 1)] + "…" : s).PadRight(w);
        Console.WriteLine(string.Join("  ", cols.Select((c, i) => Fit(c, widths[i]))));
        Console.WriteLine(string.Join("  ", widths.Select(w => new string('-', w))));
        foreach (var s in shown) Console.WriteLine(string.Join("  ", s.Select((v, i) => Fit(v, widths[i]))));
        Console.WriteLine($"\n{rows.Count} element(s){(rows.Count > limit ? $" (showing {limit}; use --limit or --xlsx)" : "")}");
        return 0;
    }

    public static int Sheets(Args a)
    {
        var files = ExpandFiles(a.Positional, "*.rvt");
        var refresh = a.Flag("refresh");
        var missing = files.Where(f => refresh || SheetCache.Load(f, out var stale) == null || stale).ToList();
        if (missing.Count > 0)
        {
            Console.WriteLine($"Reading sheets from {missing.Count} model(s) in a background Revit…");
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            ExportService.ReadSheets(missing, a.Int("revit"), TimeSpan.FromMinutes(a.Int("timeout") ?? 120), a.Flag("keep-revit-open"), Console.WriteLine, cts.Token);
            Console.WriteLine();
        }
        var ok = true;
        foreach (var f in files)
        {
            var list = SheetCache.Load(f, out var stale);
            Console.WriteLine(f + (stale ? "   (model saved since this list was read: use --refresh)" : ""));
            if (list == null) { Console.WriteLine("  (sheet list not available)"); ok = false; continue; }
            foreach (var sh in list.Sheets)
                Console.WriteLine($"  {sh.Number,-12} {sh.Name}" + (string.IsNullOrEmpty(sh.Revision) ? "" : $"   [rev {sh.Revision}]"));
            foreach (var set in list.SheetSets)
                Console.WriteLine($"  Sheet set \"{set.Name}\": {string.Join(", ", set.Items)}");
        }
        return ok ? 0 : 1;
    }

    public static int Install(Args a)
    {
        RequireWindows();
        var versions = a.Int("revit") is { } v ? [v] : RevitLauncher.InstalledRevits().Keys.ToList();
        if (versions.Count == 0) throw new InvalidOperationException("No Revit 2022+ installation found.");
        foreach (var ver in versions) Console.WriteLine($"Revit {ver}: {RevitLauncher.Install(ver)}");
        return 0;
    }

    public static int Revits()
    {
        var installed = RevitLauncher.InstalledRevits();
        if (installed.Count == 0) Console.WriteLine("No Revit 2022+ found.");
        foreach (var (v, exe) in installed) Console.WriteLine($"Revit {v}: {exe}");
        return 0;
    }

    static List<string> ExpandFiles(List<string> inputs, params string[] patterns) =>
        inputs.Count == 0 ? throw new UsageException("Give at least one file or folder.") : ExportService.ExpandFiles(inputs, patterns);

    static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("This command needs Windows with Revit installed.");
    }
}
