using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using RevitRequest.Shared;

namespace RevitRequest.Addin
{
    /// <summary>
    /// Runs a RevCode script that the app already compiled (outside Revit, so no compiler is loaded into Revit).
    /// Entry point: any public static <c>Run(Document doc, RevCodeContext ctx)</c>.
    /// </summary>
    public sealed class RevCodeRunner
    {
        readonly MethodInfo _entry;

        public RevCodeRunner(string dllPath)
        {
            var pdb = Path.ChangeExtension(dllPath, ".pdb");
            var dll = File.ReadAllBytes(dllPath);
            var sym = File.Exists(pdb) ? File.ReadAllBytes(pdb) : null;

            // The script references this add-in (for RevCodeContext). Make sure that reference resolves to the
            // copy Revit already loaded, not a second copy (which would make the types not match).
            AppDomain.CurrentDomain.AssemblyResolve += ResolveSelf;
#if NET
            // Revit 2025+: load into the same AssemblyLoadContext as this add-in (Revit may isolate add-ins).
            var alc = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(typeof(RevCodeRunner).Assembly)
                      ?? System.Runtime.Loader.AssemblyLoadContext.Default;
            Assembly asm;
            using (var ds = new MemoryStream(dll))
            using (var ps = sym != null ? new MemoryStream(sym) : null)
                asm = alc.LoadFromStream(ds, ps);
#else
            // Load from bytes: no file lock; a fresh assembly name per compile avoids clashes in one Revit session.
            var asm = sym != null ? Assembly.Load(dll, sym) : Assembly.Load(dll);
#endif

            var candidates = asm.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(m => m.Name == "Run")
                .Where(m =>
                {
                    var p = m.GetParameters();
                    return p.Length == 2 && p[0].ParameterType == typeof(Document) && p[1].ParameterType == typeof(RevCodeContext);
                })
                .ToList();
            if (candidates.Count == 0)
                throw new InvalidOperationException("RevCode script has no 'public static void Run(Document doc, RevCodeContext ctx)' method.");
            _entry = candidates[0];
        }

        static Assembly ResolveSelf(object sender, ResolveEventArgs args)
        {
            var self = typeof(RevCodeRunner).Assembly;
            return new AssemblyName(args.Name).Name == self.GetName().Name ? self : null;
        }

        public void Run(Document doc, RevCodeContext ctx)
        {
            try
            {
                _entry.Invoke(null, new object[] { doc, ctx });
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                // Surface the script's own exception, with its line number from the PDB.
                var inner = ex.InnerException;
                var where = inner.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(":line "))?.Trim();
                throw new InvalidOperationException(
                    $"{inner.GetType().Name}: {inner.Message}" + (where != null ? $"  ({where})" : ""), inner);
            }
        }

        /// <summary>Save the changed model next to the other outputs. The original file is never touched.</summary>
        public static string SaveCopy(Document doc, string outDir, string baseName)
        {
            var path = Path.Combine(outDir, baseName + "_RevCode.rvt");
            var opts = new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1, Compact = true };
            if (doc.IsWorkshared) opts.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
            doc.SaveAs(path, opts);
            return path;
        }
    }
}
