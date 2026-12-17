using System.Text;
using System.Text.RegularExpressions;
using OpenMcdf;

namespace RevitRequest.Core;

/// <summary>
/// Reads the small BasicFileInfo stream inside an .rvt/.rfa (an OLE compound file) without Revit.
/// Gives version / worksharing / central path — enough to pick which Revit to launch.
/// </summary>
public sealed class RvtInfo
{
    public string Path { get; init; }
    public int? Version { get; init; }
    public string Build { get; init; }
    public bool? Workshared { get; init; }
    public string CentralPath { get; init; }
    public string Username { get; init; }
    public string RawText { get; init; }

    public static RvtInfo Read(string path)
    {
        using var root = RootStorage.OpenRead(path);
        using var stream = root.OpenStream("BasicFileInfo");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Parse(path, ms.ToArray());
    }

    public static RvtInfo Parse(string path, byte[] data)
    {
        // The stream is a binary header followed by UTF-16LE "Key: Value" lines. Decode both ways and keep printable text.
        var text = Printable(Encoding.Unicode.GetString(data)) + "\n" + Printable(Encoding.UTF8.GetString(data));

        int? version = null;
        var m = Regex.Match(text, @"Format:\s*(20\d\d)");                         // Revit 2019+
        if (!m.Success) m = Regex.Match(text, @"Autodesk Revit (?:Architecture |Structure |MEP )?(20\d\d)"); // older
        if (m.Success) version = int.Parse(m.Groups[1].Value);

        string Field(string name) => Regex.Match(text, Regex.Escape(name) + @":[ \t]*([^\r\n]*)") is { Success: true } f ? f.Groups[1].Value.Trim() : null;
        var ws = Field("Worksharing");

        return new RvtInfo
        {
            Path = path,
            Version = version,
            Build = Field("Build"),
            Workshared = ws == null ? null : !ws.StartsWith("Not enabled", StringComparison.OrdinalIgnoreCase),
            CentralPath = Field("Central Model Path"),
            Username = Field("Username"),
            RawText = text,
        };
    }

    static string Printable(string s) => new(s.Select(c => c == '\r' || c == '\n' || (c >= ' ' && c < 0xFFFD) ? c : '\n').ToArray());
}
