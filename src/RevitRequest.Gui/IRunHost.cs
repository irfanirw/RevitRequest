using RevitRequest.Core;

namespace RevitRequest.Gui;

/// <summary>What the RevCode tab needs from the main window: the shared model list, output folder and run lock.</summary>
public interface IRunHost
{
    List<string> ModelFiles { get; }
    string OutputDirectory { get; }
    Dictionary<int, string> InstalledRevits { get; }
    int? ForcedRevitVersion { get; }
    TimeSpan Timeout { get; }
    bool KeepRevitOpen { get; }
    /// <summary>Locks the other tabs while a run is going. False if something is already running.</summary>
    bool TryBeginRun(Control owner);
    void EndRun();
    void ShowResults(ExportSummary summary);
    void OpenFolder(string path);
}
