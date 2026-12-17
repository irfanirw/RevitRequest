using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace RevitRequest.Core;

public sealed record RevCodeDiagnostic(string Severity, string Code, int Line, int Column, string Message, int EndLine = 0, int EndColumn = 0)
{
    public override string ToString() => $"({Line},{Column}) {Severity} {Code}: {Message}";
}

public sealed class RevCodeCompileResult
{
    public bool Success { get; init; }
    public List<RevCodeDiagnostic> Diagnostics { get; init; } = new();
    public string DllPath { get; init; }
    public IEnumerable<RevCodeDiagnostic> Errors => Diagnostics.Where(d => d.Severity == "error");
}

/// <summary>
/// Compiles RevCode C# outside Revit, against the installed Revit's own API DLLs and the matching .NET
/// (Framework 4.8 for Revit 2022–2024, .NET 8 for 2025–2026, .NET 10 for 2027+).
///
/// Two ways to write a script:
///  • Body only: plain statements using <c>doc</c> and <c>ctx</c> (wrapped into a Run method for you; local functions allowed).
///  • Full code: any classes, with one <c>public static void Run(Document doc, RevCodeContext ctx)</c>.
/// Common usings (System.*, Linq, Autodesk.Revit.DB.*) are added automatically.
/// Symbols REVIT2025, REVIT2024_OR_GREATER, ... are defined for version-specific code.
/// </summary>
public static class RevCodeCompiler
{
    static readonly string[] DefaultUsings =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Text",
        "Autodesk.Revit.DB", "Autodesk.Revit.DB.Architecture", "Autodesk.Revit.DB.Structure",
        "Autodesk.Revit.DB.Mechanical", "Autodesk.Revit.DB.Plumbing", "Autodesk.Revit.DB.Electrical",
        "RevitRequest.Shared",
    ];

    static readonly Regex HasTypeDeclaration = new(@"^\s*(public\s+|internal\s+|static\s+|sealed\s+|partial\s+)*(class|struct|record)\s+\w+", RegexOptions.Multiline);

    public static bool IsFullCode(string code) => HasTypeDeclaration.IsMatch(StripComments(code));

    public static RevCodeCompileResult Compile(string code, int revitVersion, string outputDll)
    {
        var refs = References(revitVersion);
        var symbols = Enumerable.Range(RevitLauncher.MinVersion, revitVersion - RevitLauncher.MinVersion + 1)
            .Select(v => $"REVIT{v}_OR_GREATER").Append($"REVIT{revitVersion}");
        var parse = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: symbols);
        var tree = CSharpSyntaxTree.ParseText(Wrap(code), parse, path: "RevCode.cs", encoding: Encoding.UTF8);

        var name = "RevCode_" + Guid.NewGuid().ToString("N")[..12];
        var compilation = CSharpCompilation.Create(name, [tree], refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Debug, // keeps line numbers in runtime errors
                nullableContextOptions: NullableContextOptions.Disable,
                platform: Platform.AnyCpu)); // Revit is x64 anyway; AnyCpu avoids mismatch warnings with x64 runtime DLLs

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputDll))!);
        var pdbPath = Path.ChangeExtension(outputDll, ".pdb");
        EmitResult emit;
        using (var dll = File.Create(outputDll))
        using (var pdb = File.Create(pdbPath))
            emit = compilation.Emit(dll, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));

        var diags = emit.Diagnostics
            .Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Where(d => d.Id != "CS0105") // duplicate using: harmless since we add common usings
            .Select(d =>
            {
                var pos = d.Location.GetMappedLineSpan();
                return new RevCodeDiagnostic(d.Severity == DiagnosticSeverity.Error ? "error" : "warning", d.Id,
                    pos.StartLinePosition.Line + 1, pos.StartLinePosition.Character + 1, d.GetMessage(),
                    pos.EndLinePosition.Line + 1, pos.EndLinePosition.Character + 1);
            })
            .OrderBy(d => d.Severity == "error" ? 0 : 1).ThenBy(d => d.Line).ToList();

        if (!emit.Success)
        {
            TryDelete(outputDll);
            TryDelete(pdbPath);
        }
        return new RevCodeCompileResult { Success = emit.Success, Diagnostics = diags, DllPath = emit.Success ? outputDll : null };
    }

    /// <summary>Adds usings and, for body-only scripts, the Run method. #line keeps error line numbers matching the editor.</summary>
    public static string Wrap(string code)
    {
        var sb = new StringBuilder();
        foreach (var u in DefaultUsings) sb.Append("using ").Append(u).AppendLine(";");
        if (IsFullCode(code))
        {
            sb.AppendLine("#line 1").AppendLine(code);
        }
        else
        {
            sb.AppendLine("public static class RevCodeScript")
              .AppendLine("{")
              .AppendLine("public static void Run(Document doc, RevCodeContext ctx)")
              .AppendLine("{")
              .AppendLine("#line 1")
              .AppendLine(code)
              .AppendLine("#line default")
              .AppendLine("}")
              .AppendLine("}");
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- references

    static List<MetadataReference> References(int revitVersion)
    {
        var revitDir = Environment.GetEnvironmentVariable("REVITREQUEST_REVITAPI_DIR") is { Length: > 0 } d ? d
            : RevitLauncher.InstalledRevits().TryGetValue(revitVersion, out var exe) ? Path.GetDirectoryName(exe)
            : throw new InvalidOperationException($"Revit {revitVersion} is not installed, so its API can't be referenced. Pick an installed version.");

        var files = new List<string>();
        foreach (var api in new[] { "RevitAPI.dll", "RevitAPIUI.dll" })
        {
            var p = Path.Combine(revitDir, api);
            if (!File.Exists(p)) throw new FileNotFoundException($"{api} not found in {revitDir}");
            files.Add(p);
        }
        files.Add(RevitLauncher.AddinDll(revitVersion)); // RevCodeContext lives here, same assembly Revit already loaded
        files.AddRange(FrameworkAssemblies(revitVersion));

        return files.Distinct(StringComparer.OrdinalIgnoreCase).Where(IsManaged)
            .Select(f => (MetadataReference)MetadataReference.CreateFromFile(f)).ToList();
    }

    static IEnumerable<string> FrameworkAssemblies(int revitVersion)
    {
        if (Environment.GetEnvironmentVariable("REVITREQUEST_DOTNET_DIR") is { Length: > 0 } overrideDir)
            return Directory.GetFiles(overrideDir, "*.dll");

        if (revitVersion < 2025)
        {
            // .NET Framework 4.8 ships with Windows; its runtime assemblies work fine as compile references.
            var fx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Microsoft.NET", "Framework64", "v4.0.30319");
            string[] names = ["mscorlib", "System", "System.Core", "System.Data", "System.Drawing", "System.Xml", "System.Xml.Linq",
                              "System.Windows.Forms", "Microsoft.CSharp", "System.Runtime.Serialization", "System.Numerics", "netstandard"];
            var list = names.Select(n => Path.Combine(fx, n + ".dll")).Where(File.Exists).ToList();
            var facades = Path.Combine(fx, "WPF"); // PresentationCore etc. for WPF-using scripts
            list.AddRange(new[] { "PresentationCore", "PresentationFramework", "WindowsBase" }
                .Select(n => Path.Combine(facades, n + ".dll")).Where(File.Exists));
            if (list.Count == 0) throw new DirectoryNotFoundException($".NET Framework 4.8 not found in {fx}");
            return list;
        }

        // Revit 2025+ runs on the shared .NET runtime installed under Program Files\dotnet.
        var major = revitVersion >= 2027 ? 10 : 8;
        var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared");
        var result = new List<string>();
        foreach (var fw in new[] { "Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App" })
        {
            var root = Path.Combine(shared, fw);
            var dir = Directory.Exists(root)
                ? Directory.GetDirectories(root, $"{major}.*").OrderByDescending(v => Version.TryParse(Path.GetFileName(v), out var x) ? x : new Version()).FirstOrDefault()
                : null;
            if (dir == null)
            {
                if (fw == "Microsoft.NETCore.App") throw new DirectoryNotFoundException($".NET {major} runtime not found in {root} (Revit {revitVersion} needs it).");
                continue;
            }
            result.AddRange(Directory.GetFiles(dir, "*.dll"));
        }
        return result;
    }

    static bool IsManaged(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var pe = new PEReader(fs);
            return pe.HasMetadata && System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe).IsAssembly;
        }
        catch { return false; }
    }

    static string StripComments(string code) =>
        Regex.Replace(code, @"//[^\n]*|/\*.*?\*/|""(?:\\.|[^""\\])*""", "", RegexOptions.Singleline);

    static void TryDelete(string p) { try { File.Delete(p); } catch { } }
}
