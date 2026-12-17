using System.Security.Cryptography;
using System.Text;
using RevitRequest.Shared;

namespace RevitRequest.Core;

/// <summary>
/// Sheet lists read from models, kept per model in %LocalAppData%\RevitRequest\sheet-lists so the
/// sheet picker works without starting Revit. Refreshed by every PDF/DWG export and by "Read sheets".
/// </summary>
public static class SheetCache
{
    public static string Folder => Environment.GetEnvironmentVariable("REVITREQUEST_SHEET_CACHE") is { Length: > 0 } dir
        ? dir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitRequest", "sheet-lists");

    static string PathFor(string model)
    {
        var full = Path.GetFullPath(model).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..12];
        return Path.Combine(Folder, $"{Names.Safe(Path.GetFileNameWithoutExtension(model))}-{hash}.sheets.json");
    }

    /// <summary>The cached list, or null. <paramref name="stale"/> is true when the model was saved after it was read.</summary>
    public static ModelSheets Load(string model, out bool stale)
    {
        stale = false;
        var path = PathFor(model);
        if (!File.Exists(path)) return null;
        try
        {
            var sheets = Json.Read<ModelSheets>(path);
            stale = File.Exists(model) && File.GetLastWriteTimeUtc(model) > sheets.SourceWriteTimeUtc.AddSeconds(2);
            return sheets;
        }
        catch { return null; }
    }

    /// <summary>Copies a <c>*.sheets.json</c> written by the add-in into the cache.</summary>
    public static void Store(string model, string sheetsJson)
    {
        var sheets = Json.Read<ModelSheets>(sheetsJson);
        sheets.SourceFile = model;
        sheets.SourceWriteTimeUtc = File.Exists(model) ? File.GetLastWriteTimeUtc(model) : DateTime.UtcNow;
        Directory.CreateDirectory(Folder);
        Json.Write(PathFor(model), sheets);
    }
}
