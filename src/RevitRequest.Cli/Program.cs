using RevitRequest.Cli;
using RevitRequest.Shared;

const string Usage = """
RevitRequest — batch IFC / NWC / PDF / DWG / Excel from .rvt files using your installed Revit in the background.

USAGE
  revitrequest info    <file.rvt|folder>...                 Revit version & worksharing (no Revit needed)
  revitrequest export  <file.rvt|folder>... [options]       Run exports in a hidden Revit session
  revitrequest query   <model.elements.json> [options]      Filter an exported element list (no Revit needed)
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
        RequireWindows();
        var all = a.Flag("all");
        var job = new ExportJob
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
        };
        if (!(job.Ifc || job.Nwc || job.Pdf || job.Dwg || job.Elements))
            throw new UsageException("Nothing to do: pass --ifc, --nwc, --pdf, --dwg, --xlsx or --all.");

        var files = ExpandFiles(a.Positional, "*.rvt");
        var outDir = Path.GetFullPath(a.Get("out", "RevitRequest-output"));
        var timeout = TimeSpan.FromMinutes(a.Int("timeout") ?? 120);
        var forced = a.Int("revit");
        var installed = RevitLauncher.InstalledRevits();
        if (installed.Count == 0) throw new InvalidOperationException("No Revit 2022+ installation found under Program Files\\Autodesk.");

        // One Revit session per Revit version, processing all files of that version.
        var groups = new Dictionary<int, List<string>>();
        foreach (var f in files)
        {
            int? fileVer = null;
            try { fileVer = RvtInfo.Read(f).Version; } catch { }
            var ver = forced ?? RevitLauncher.PickVersion(fileVer, installed);
            if (ver is null || !installed.ContainsKey(ver.Value))
            {
                Console.Error.WriteLine($"Skipping {f}: saved in Revit {fileVer}, no suitable Revit installed ({string.Join(", ", installed.Keys)}).");
                continue;
            }
            if (!groups.TryGetValue(ver.Value, out var list)) groups[ver.Value] = list = new List<string>();
            list.Add(f);
        }

        var failures = 0;
        foreach (var (ver, list) in groups.OrderBy(g => g.Key))
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var jobDir = Path.Combine(outDir, "_jobs");
            job.Files = list;
            job.OutputDirectory = outDir;
            job.ResultPath = Path.Combine(jobDir, $"job-{stamp}-{ver}.result.json");
            job.LogPath = Path.Combine(jobDir, $"job-{stamp}-{ver}.log");
            Console.WriteLine($"Revit {ver}: {list.Count} file(s)");

            var result = RevitLauncher.Run(ver, installed[ver], job, Path.Combine(jobDir, $"job-{stamp}-{ver}.json"), timeout);
            if (result.FatalError != null) { Console.Error.WriteLine("  FAILED: " + result.FatalError); failures++; continue; }

            foreach (var fr in result.Files)
            {
                Console.WriteLine($"\n  {Path.GetFileName(fr.File)}");
                if (fr.ElementsJson != null && File.Exists(fr.ElementsJson))
                {
                    var set = Json.Read<ModelElements>(fr.ElementsJson);
                    var xlsx = Path.ChangeExtension(fr.ElementsJson, null).Replace(".elements", "") + ".elements.xlsx";
                    XlsxWriter.Write(xlsx, set.Elements, fr.File);
                    fr.Outputs.Add(xlsx);
                }
                foreach (var o in fr.Outputs) Console.WriteLine($"    OK  {o}");
                foreach (var e in fr.Errors) Console.WriteLine($"    ERR {e}");
                if (!fr.Opened || fr.Errors.Count > 0) failures++;
            }
        }
        Console.WriteLine($"\nDone. Output: {outDir}");
        return failures == 0 ? 0 : 1;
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

    static List<string> ExpandFiles(List<string> inputs, params string[] patterns)
    {
        if (inputs.Count == 0) throw new UsageException("Give at least one file or folder.");
        var files = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
                files.AddRange(patterns.SelectMany(p => Directory.GetFiles(input, p, SearchOption.AllDirectories))
                    .Where(f => !IsBackup(f)).OrderBy(f => f));
            else if (File.Exists(input)) files.Add(Path.GetFullPath(input));
            else throw new UsageException($"Not found: {input}");
        }
        return files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Revit backups look like Model.0001.rvt; skip them when scanning folders.
    static bool IsBackup(string f) => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"\.\d{4}\.r(vt|fa)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("This command needs Windows with Revit installed.");
    }
}
