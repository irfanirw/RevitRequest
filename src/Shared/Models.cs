// Shared between the CLI (net8.0) and the Revit add-in (net48 / net8.0-windows / net10.0-windows).
// Kept dependency-free on purpose: the add-in runs inside Revit's process, where third-party
// JSON libraries can clash with the versions Revit already loaded.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RevitRequest.Shared
{
    /// <summary>What the CLI asks the add-in to do. Written to disk and passed via env var.</summary>
    [DataContract]
    public class ExportJob
    {
        [DataMember] public List<string> Files { get; set; } = new List<string>();
        [DataMember] public string OutputDirectory { get; set; } = "";
        [DataMember] public string ResultPath { get; set; } = "";
        [DataMember] public string LogPath { get; set; } = "";

        [DataMember] public bool Ifc { get; set; }
        [DataMember] public bool Nwc { get; set; }
        [DataMember] public bool Pdf { get; set; }
        [DataMember] public bool Dwg { get; set; }
        [DataMember] public bool Elements { get; set; }
        /// <summary>Write the model's sheet list and saved sheet sets (<c>*.sheets.json</c>). Also done on every PDF/DWG export.</summary>
        [DataMember] public bool ListSheets { get; set; }

        /// <summary>Sheet numbers to print/export (supports trailing * wildcard). Empty = all sheets.</summary>
        [DataMember] public List<string> Sheets { get; set; } = new List<string>();
        /// <summary>Name of a saved View/Sheet Set. Overrides <see cref="Sheets"/> when set.</summary>
        [DataMember] public string ViewSetName { get; set; }
        /// <summary>3D view name to scope NWC/IFC export. Empty = whole model.</summary>
        [DataMember] public string View3DName { get; set; }
        /// <summary>IFC version enum name, e.g. IFC2x3CV2, IFC4, IFC4RV. Empty = Revit default.</summary>
        [DataMember] public string IfcVersion { get; set; }
        /// <summary>Saved DWG export setup name in the model. Empty = Revit defaults.</summary>
        [DataMember] public string DwgSetupName { get; set; }
        [DataMember] public bool PdfCombine { get; set; }
        /// <summary>Category names to include in the element list. Empty = all model categories.</summary>
        [DataMember] public List<string> Categories { get; set; } = new List<string>();
        [DataMember] public bool IncludeTypeParameters { get; set; } = true;
        [DataMember] public bool ExitRevitWhenDone { get; set; } = true;

        /// <summary>RevCode: compiled user script (DLL, with .pdb next to it) to run on each model before any export.</summary>
        [DataMember] public string ScriptAssemblyPath { get; set; }
        /// <summary>RevCode: if the script changed the model, save it as a copy in the output folder (originals are never overwritten).</summary>
        [DataMember] public bool SaveModifiedCopy { get; set; }
    }

    [DataContract]
    public class JobResult
    {
        [DataMember] public DateTime Started { get; set; }
        [DataMember] public DateTime Finished { get; set; }
        [DataMember] public string RevitVersion { get; set; }
        [DataMember] public List<FileResult> Files { get; set; } = new List<FileResult>();
        [DataMember] public string FatalError { get; set; }
    }

    [DataContract]
    public class FileResult
    {
        [DataMember] public string File { get; set; }
        [DataMember] public bool Opened { get; set; }
        [DataMember] public List<string> Outputs { get; set; } = new List<string>();
        [DataMember] public List<string> Errors { get; set; } = new List<string>();
        [DataMember] public string ElementsJson { get; set; }
        [DataMember] public string RevCodeJson { get; set; }
        [DataMember] public string SheetsJson { get; set; }
    }

    /// <summary>The printable sheets and saved View/Sheet Sets of one model, for the sheet picker.</summary>
    [DataContract]
    public class ModelSheets
    {
        [DataMember] public string SourceFile { get; set; }
        [DataMember] public string RevitVersion { get; set; }
        [DataMember] public DateTime ExportedAt { get; set; }
        /// <summary>Last-write time of the .rvt when the list was read, to tell when the cached list is out of date.</summary>
        [DataMember] public DateTime SourceWriteTimeUtc { get; set; }
        [DataMember] public List<SheetRow> Sheets { get; set; } = new List<SheetRow>();
        [DataMember] public List<SheetSetRow> SheetSets { get; set; } = new List<SheetSetRow>();
    }

    [DataContract]
    public class SheetRow
    {
        [DataMember] public string Number { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public string Revision { get; set; }
    }

    [DataContract]
    public class SheetSetRow
    {
        [DataMember] public string Name { get; set; }
        /// <summary>Sheet numbers in the set; views that are not sheets appear as "View: name".</summary>
        [DataMember] public List<string> Items { get; set; } = new List<string>();
    }

    [DataContract]
    public class ModelElements
    {
        [DataMember] public string SourceFile { get; set; }
        [DataMember] public string RevitVersion { get; set; }
        [DataMember] public DateTime ExportedAt { get; set; }
        [DataMember] public List<ElementRow> Elements { get; set; } = new List<ElementRow>();
    }

    [DataContract]
    public class ElementRow
    {
        [DataMember] public long Id { get; set; }
        [DataMember] public string UniqueId { get; set; }
        [DataMember] public string Category { get; set; }
        [DataMember] public string Family { get; set; }
        [DataMember] public string Type { get; set; }
        [DataMember] public string Level { get; set; }
        [DataMember] public Dictionary<string, string> Parameters { get; set; } = new Dictionary<string, string>();
    }

    // ---------------------------------------------------------------- RevCode

    /// <summary>
    /// The <c>ctx</c> object a RevCode script receives next to <c>doc</c>:
    /// <c>ctx.WriteLine(...)</c> prints to the log, <c>ctx.Table("Rooms", "Number", "Name").AddRow(a, b)</c> becomes an Excel sheet.
    /// </summary>
    public class RevCodeContext
    {
        readonly Action<string> _write;
        public RevCodeContext(string modelPath, string outputDirectory, string revitVersion, Action<string> write)
        {
            ModelPath = modelPath;
            OutputDirectory = outputDirectory;
            RevitVersion = revitVersion;
            _write = write;
        }

        /// <summary>Full path of the .rvt being processed.</summary>
        public string ModelPath { get; }
        /// <summary>This model's output folder: write your own files here.</summary>
        public string OutputDirectory { get; }
        /// <summary>Revit version running the script, e.g. "2025".</summary>
        public string RevitVersion { get; }
        public RevCodeOutput Output { get; } = new RevCodeOutput();

        public void WriteLine(object value = null)
        {
            var text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
            Output.Lines.Add(text);
            _write?.Invoke(text);
        }

        /// <summary>Gets or creates a named table. Each table becomes a sheet in &lt;model&gt;.revcode.xlsx.</summary>
        public RevCodeTable Table(string name, params string[] headers)
        {
            var t = Output.Tables.Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (t != null) return t;
            t = new RevCodeTable { Name = name, Headers = new List<string>(headers ?? new string[0]) };
            Output.Tables.Add(t);
            return t;
        }
    }

    [DataContract]
    public class RevCodeTable
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public List<string> Headers { get; set; } = new List<string>();
        [DataMember] public List<List<string>> Rows { get; set; } = new List<List<string>>();

        public RevCodeTable AddRow(params object[] values)
        {
            var row = new List<string>();
            foreach (var v in values ?? new object[0])
                row.Add(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "");
            Rows.Add(row);
            return this;
        }
    }

    [DataContract]
    public class RevCodeOutput
    {
        [DataMember] public string SourceFile { get; set; }
        [DataMember] public List<string> Lines { get; set; } = new List<string>();
        [DataMember] public List<RevCodeTable> Tables { get; set; } = new List<RevCodeTable>();
    }

    public static class Json
    {
        static readonly DataContractJsonSerializerSettings Settings = new DataContractJsonSerializerSettings
        {
            UseSimpleDictionaryFormat = true,
            DateTimeFormat = new DateTimeFormat("yyyy-MM-ddTHH:mm:ssK"),
        };

        public static void Write<T>(string path, T value)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
                new DataContractJsonSerializer(typeof(T), Settings).WriteObject(fs, value);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path); // atomic-ish: readers never see a half-written file
        }

        public static T Read<T>(string path)
        {
            using (var fs = File.OpenRead(path))
                return (T)new DataContractJsonSerializer(typeof(T), Settings).ReadObject(fs);
        }
    }

    public static class Names
    {
        public const string JobEnvVar = "REVITREQUEST_JOB";

        public static string Safe(string name)
        {
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
                sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            return sb.ToString();
        }
    }
}
