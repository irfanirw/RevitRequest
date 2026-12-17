using System.Diagnostics;
using RevitRequest.Shared;

namespace RevitRequest.Core;

/// <summary>Finds installed Revit versions, registers the add-in, and runs a job in a background Revit session.</summary>
public static class RevitLauncher
{
    public const int MinVersion = 2022;
    public const int MaxVersion = 2030;

    public static string AddinRoot =>
        Environment.GetEnvironmentVariable("REVITREQUEST_ADDIN_DIR") is { Length: > 0 } d ? d : Path.Combine(AppContext.BaseDirectory, "Addin");

    public static Dictionary<int, string> InstalledRevits()
    {
        var found = new Dictionary<int, string>();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrEmpty(pf)) return found;
        for (var v = MinVersion; v <= MaxVersion; v++)
        {
            var exe = Path.Combine(pf, "Autodesk", $"Revit {v}", "Revit.exe");
            if (File.Exists(exe)) found[v] = exe;
        }
        return found;
    }

    /// <summary>Exact match if installed, else the lowest newer version (Revit upgrades in memory; nothing is saved).</summary>
    public static int? PickVersion(int? fileVersion, Dictionary<int, string> installed)
    {
        if (installed.Count == 0) return null;
        if (fileVersion is null) return installed.Keys.Max();
        var candidates = installed.Keys.Where(v => v >= fileVersion).OrderBy(v => v).ToList();
        return candidates.Count > 0 ? candidates[0] : null;
    }

    public static string AddinDll(int version)
    {
        // Add-ins are built per API generation; fall back to the nearest lower build (e.g. 2023 → 2022 build).
        for (var v = version; v >= MinVersion; v--)
        {
            var dll = Path.Combine(AddinRoot, v.ToString(), "RevitRequest.Addin.dll");
            if (File.Exists(dll)) return dll;
        }
        throw new FileNotFoundException($"No RevitRequest add-in build for Revit {version} under {AddinRoot}. Run build.ps1.");
    }

    public static string ManifestPath(int version) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "Revit", "Addins", version.ToString(), "RevitRequest.addin");

    public static string Install(int version)
    {
        var dll = AddinDll(version);
        var manifest = ManifestPath(version);
        var xml = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <RevitAddIns>
              <AddIn Type="Application">
                <Name>RevitRequest</Name>
                <Assembly>{System.Security.SecurityElement.Escape(dll)}</Assembly>
                <AddInId>7B4E1E36-5C3A-4F7E-9C21-3F0B7E4A9D11</AddInId>
                <FullClassName>RevitRequest.Addin.App</FullClassName>
                <VendorId>RREQ</VendorId>
                <VendorDescription>RevitRequest batch exporter (inactive unless launched by revitrequest)</VendorDescription>
              </AddIn>
            </RevitAddIns>
            """;
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        if (!File.Exists(manifest) || File.ReadAllText(manifest) != xml) File.WriteAllText(manifest, xml);
        return manifest;
    }

    public static JobResult Run(int version, string revitExe, ExportJob job, string jobPath, TimeSpan timeout,
        Action<string> log, CancellationToken cancel = default)
    {
        Install(version);
        if (File.Exists(job.ResultPath)) File.Delete(job.ResultPath);
        Json.Write(jobPath, job);

        var psi = new ProcessStartInfo(revitExe, "/nosplash")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(revitExe)!,
        };
        psi.Environment[Names.JobEnvVar] = jobPath;

        log($"  Starting Revit {version} in background (log: {job.LogPath})");
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Revit.");
        var sw = Stopwatch.StartNew();
        long logLen = 0;

        while (!File.Exists(job.ResultPath))
        {
            if (proc.WaitForExit(2000)) break;
            logLen = Tail(job.LogPath, logLen, log);
            if (cancel.IsCancellationRequested)
            {
                log("  Cancelled; stopping Revit.");
                Kill(proc);
                return new JobResult { FatalError = "Cancelled by user." };
            }
            if (sw.Elapsed > timeout)
            {
                log($"  Timed out after {timeout.TotalMinutes:0} min; stopping Revit.");
                Kill(proc);
                break;
            }
        }
        Tail(job.LogPath, logLen, log);

        // Add-in posts "Exit Revit"; give it a moment, then make sure the process is gone.
        if (!proc.WaitForExit(60_000)) Kill(proc);

        return File.Exists(job.ResultPath)
            ? Json.Read<JobResult>(job.ResultPath)
            : new JobResult { FatalError = $"Revit exited without producing a result (exit code {Safe(() => proc.ExitCode)}). " +
                                           "If this is the first run, Revit may be waiting on the 'Load add-in?' security prompt — " +
                                           "open Revit once normally and choose 'Always Load' for RevitRequest." };
    }

    static long Tail(string path, long from, Action<string> log)
    {
        try
        {
            if (!File.Exists(path)) return from;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length <= from) return from;
            fs.Seek(from, SeekOrigin.Begin);
            using var sr = new StreamReader(fs);
            foreach (var line in sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries))
                log("    | " + line.TrimEnd());
            return fs.Length;
        }
        catch (IOException) { return from; }
    }

    static void Kill(Process p) { try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { } }
    static string Safe(Func<int> f) { try { return f().ToString(); } catch { return "?"; } }
}
