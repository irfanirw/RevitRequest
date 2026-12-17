using System.Runtime.Serialization;
using RevitRequest.Shared;

namespace RevitRequest.Gui;

/// <summary>Last-used choices, remembered in %AppData%\RevitRequest\gui-settings.json.</summary>
[DataContract]
public sealed class GuiSettings
{
    [DataMember] public List<string> Files { get; set; }
    [DataMember] public string OutputDirectory { get; set; }
    [DataMember] public bool Ifc { get; set; }
    [DataMember] public bool Nwc { get; set; }
    [DataMember] public bool Pdf { get; set; }
    [DataMember] public bool Dwg { get; set; }
    [DataMember] public bool Xlsx { get; set; }
    [DataMember] public string Sheets { get; set; }
    [DataMember] public string ViewSet { get; set; }
    [DataMember] public string View3D { get; set; }
    [DataMember] public string IfcVersion { get; set; }
    [DataMember] public string DwgSetup { get; set; }
    [DataMember] public string Categories { get; set; }
    [DataMember] public bool PdfCombine { get; set; }
    [DataMember] public bool TypeParams { get; set; }
    [DataMember] public bool KeepRevitOpen { get; set; }
    [DataMember] public int RevitVersion { get; set; }      // 0 = auto
    [DataMember] public int TimeoutMinutes { get; set; }
    [DataMember] public string ElementsJson { get; set; }
    [DataMember] public string RevCodeScript { get; set; }
    [DataMember] public string RevCodeFile { get; set; }
    [DataMember] public bool RevCodeSaveCopy { get; set; }
    [DataMember] public ThemeMode Theme { get; set; }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RevitRequest", "gui-settings.json");

    public static GuiSettings Load()
    {
        try { if (File.Exists(FilePath)) return Json.Read<GuiSettings>(FilePath); } catch { /* corrupt → defaults */ }
        return new GuiSettings
        {
            Xlsx = true,
            TypeParams = true,
            TimeoutMinutes = 120,
            OutputDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RevitRequest-output"),
        };
    }

    public void Save()
    {
        try { Json.Write(FilePath, this); } catch { /* not critical */ }
    }
}
