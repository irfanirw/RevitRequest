using System.Text.RegularExpressions;
using RevitRequest.Shared;

namespace RevitRequest.Core;

public sealed class ExportRequest
{
    public List<string> Files { get; set; } = new();
    public string OutputDirectory { get; set; } = "RevitRequest-output";
    /// <summary>Force this Revit version; null = match each file's version.</summary>
    public int? RevitVersion { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(120);
    /// <summary>What to export and how. Files/paths in it are filled in per Revit session.</summary>
    public ExportJob Options { get; set; } = new();
    /// <summary>RevCode C# to run on every model (compiled per Revit version before Revit starts). Null = none.</summary>
    public string Script { get; set; }
}

public sealed class ExportSummary
{
    public List<FileResult> Files { get; } = new();
    public List<string> Problems { get; } = new();
    public string OutputDirectory { get; set; }
    public bool Success => Problems.Count == 0 && Files.All(f => f.Opened && f.Errors.Count == 0);
}

/// <summary>Groups files by Revit version, runs one background Revit session per group, then writes Excel files.</summary>
public static class ExportService
{
    public static ExportSummary Run(ExportRequest req, Action<string> log, CancellationToken cancel = default)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Exporting needs Windows with Revit installed.");
        var o = req.Options;
        var hasScript = !string.IsNullOrWhiteSpace(req.Script);
        if (!(o.Ifc || o.Nwc || o.Pdf || o.Dwg || o.Elements || o.ListSheets || hasScript))
            throw new UsageException("Nothing to do: choose at least one of IFC, NWC, PDF, DWG, Excel or a RevCode script.");
        if (req.Files.Count == 0) throw new UsageException("No .rvt files selected.");

        var summary = new ExportSummary { OutputDirectory = Path.GetFullPath(req.OutputDirectory) };
        var installed = RevitLauncher.InstalledRevits();
        if (installed.Count == 0) throw new InvalidOperationException("No Revit 2022+ installation found under Program Files\\Autodesk.");

        // One Revit session per Revit version, processing all files of that version.
        var groups = new SortedDictionary<int, List<string>>();
        foreach (var f in req.Files)
        {
            int? fileVer = null;
            try { fileVer = RvtInfo.Read(f).Version; } catch { }
            var ver = req.RevitVersion ?? RevitLauncher.PickVersion(fileVer, installed);
            if (ver is null || !installed.ContainsKey(ver.Value))
            {
                var msg = $"Skipped {Path.GetFileName(f)}: saved in Revit {fileVer?.ToString() ?? "?"}, no suitable Revit installed ({string.Join(", ", installed.Keys)}).";
                summary.Problems.Add(msg);
                log(msg);
                continue;
            }
            if (!groups.TryGetValue(ver.Value, out var list)) groups[ver.Value] = list = new List<string>();
            list.Add(f);
        }

        foreach (var (ver, list) in groups)
        {
            cancel.ThrowIfCancellationRequested();
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var jobDir = Path.Combine(summary.OutputDirectory, "_jobs");
            o.Files = list;
            o.OutputDirectory = summary.OutputDirectory;
            o.ResultPath = Path.Combine(jobDir, $"job-{stamp}-{ver}.result.json");
            o.LogPath = Path.Combine(jobDir, $"job-{stamp}-{ver}.log");
            log($"Revit {ver}: {list.Count} file(s)");

            o.ScriptAssemblyPath = null;
            if (hasScript)
            {
                // Compile before starting Revit: syntax/API mistakes fail in seconds, not after Revit has loaded.
                var compiled = RevCodeCompiler.Compile(req.Script, ver, Path.Combine(jobDir, $"revcode-{stamp}-{ver}.dll"));
                foreach (var d in compiled.Diagnostics) log($"  RevCode {d}");
                if (!compiled.Success)
                    throw new UsageException($"RevCode script does not compile for Revit {ver}:\n" + string.Join("\n", compiled.Errors.Take(20)));
                o.ScriptAssemblyPath = compiled.DllPath;
            }

            var result = RevitLauncher.Run(ver, installed[ver], o, Path.Combine(jobDir, $"job-{stamp}-{ver}.json"), req.Timeout, log, cancel);
            if (result.FatalError != null)
            {
                summary.Problems.Add($"Revit {ver}: {result.FatalError}");
                log("  FAILED: " + result.FatalError);
                if (cancel.IsCancellationRequested) break;
                continue;
            }

            foreach (var fr in result.Files)
            {
                log($"  {Path.GetFileName(fr.File)}");
                if (fr.SheetsJson != null && File.Exists(fr.SheetsJson))
                {
                    try { SheetCache.Store(fr.File, fr.SheetsJson); }
                    catch (Exception ex) { log($"    (could not cache the sheet list: {ex.Message})"); }
                }
                if (fr.ElementsJson != null && File.Exists(fr.ElementsJson))
                {
                    try
                    {
                        var set = Json.Read<ModelElements>(fr.ElementsJson);
                        var xlsx = Regex.Replace(fr.ElementsJson, @"\.json$", ".xlsx", RegexOptions.IgnoreCase);
                        XlsxWriter.Write(xlsx, set.Elements, fr.File);
                        fr.Outputs.Add(xlsx);
                    }
                    catch (Exception ex) { fr.Errors.Add("Excel: " + ex.Message); }
                }
                if (fr.RevCodeJson != null && File.Exists(fr.RevCodeJson))
                {
                    try
                    {
                        var output = Json.Read<RevCodeOutput>(fr.RevCodeJson);
                        if (output.Tables is { Count: > 0 })
                        {
                            var xlsx = Regex.Replace(fr.RevCodeJson, @"\.json$", ".xlsx", RegexOptions.IgnoreCase);
                            XlsxWriter.WriteTables(xlsx, output.Tables);
                            fr.Outputs.Add(xlsx);
                        }
                    }
                    catch (Exception ex) { fr.Errors.Add("RevCode Excel: " + ex.Message); }
                }
                foreach (var x in fr.Outputs) log($"    OK  {x}");
                foreach (var e in fr.Errors) log($"    ERR {e}");
                summary.Files.Add(fr);
            }
        }
        return summary;
    }

    /// <summary>Opens each model in a background Revit only to read its sheets and sheet sets into <see cref="SheetCache"/>.</summary>
    public static ExportSummary ReadSheets(IEnumerable<string> files, int? revitVersion, TimeSpan timeout, bool keepRevitOpen,
        Action<string> log, CancellationToken cancel = default) =>
        Run(new ExportRequest
        {
            Files = files.ToList(),
            OutputDirectory = Path.Combine(SheetCache.Folder, "_read"),
            RevitVersion = revitVersion,
            Timeout = timeout,
            Options = new ExportJob { ListSheets = true, ExitRevitWhenDone = !keepRevitOpen },
        }, log, cancel);

    /// <summary>Expands folders to the matching files inside (recursively), skipping Revit backups like Model.0001.rvt.</summary>
    public static List<string> ExpandFiles(IEnumerable<string> inputs, params string[] patterns)
    {
        var files = new List<string>();
        foreach (var input in inputs)
        {
            if (Directory.Exists(input))
                files.AddRange(patterns.SelectMany(p => Directory.GetFiles(input, p, SearchOption.AllDirectories))
                    .Where(f => !IsBackup(f)).OrderBy(f => f));
            else if (File.Exists(input)) files.Add(input);
            else throw new UsageException($"Not found: {input}");
        }
        return files.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsBackup(string f) => Regex.IsMatch(Path.GetFileName(f), @"\.\d{4}\.r(vt|fa)$", RegexOptions.IgnoreCase);
}
