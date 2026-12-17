using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using RevitRequest.Shared;

namespace RevitRequest.Addin
{
    public class JobRunner
    {
        readonly Application _app;
        readonly ExportJob _job;
        readonly Logger _log;

        public JobRunner(Application app, ExportJob job, Logger log) { _app = app; _job = job; _log = log; }

        public void Run(JobResult result)
        {
            foreach (var file in _job.Files)
            {
                var fr = new FileResult { File = file };
                result.Files.Add(fr);
                Document doc = null;
                try
                {
                    _log.Info($"Opening {file}");
                    doc = Open(file);
                    fr.Opened = true;
                    var baseName = Names.Safe(Path.GetFileNameWithoutExtension(file));
                    var outDir = Path.Combine(_job.OutputDirectory, baseName);
                    Directory.CreateDirectory(outDir);

                    Step(fr, "IFC", _job.Ifc, () => Exporters.Ifc(doc, _job, outDir, baseName));
                    Step(fr, "NWC", _job.Nwc, () => Exporters.Nwc(doc, _job, outDir, baseName));
                    Step(fr, "PDF", _job.Pdf, () => Exporters.Pdf(doc, _job, Path.Combine(outDir, "PDF"), baseName));
                    Step(fr, "DWG", _job.Dwg, () => Exporters.Dwg(doc, _job, Path.Combine(outDir, "DWG"), baseName));
                    Step(fr, "Elements", _job.Elements, () =>
                    {
                        var path = Path.Combine(outDir, baseName + ".elements.json");
                        var set = ElementExtractor.Extract(doc, _job);
                        set.SourceFile = file;
                        set.RevitVersion = _app.VersionNumber;
                        Json.Write(path, set);
                        fr.ElementsJson = path;
                        _log.Info($"  {set.Elements.Count} elements");
                        return new[] { path };
                    });
                }
                catch (Exception ex)
                {
                    fr.Errors.Add("Open: " + ex.Message);
                    _log.Error($"{file}: {ex}");
                }
                finally
                {
                    try { doc?.Close(false); } catch (Exception ex) { _log.Error("Close: " + ex.Message); }
                }
            }
        }

        void Step(FileResult fr, string name, bool enabled, Func<IEnumerable<string>> action)
        {
            if (!enabled) return;
            try
            {
                _log.Info($"  {name} export...");
                var outputs = action().ToList();
                fr.Outputs.AddRange(outputs);
                foreach (var o in outputs) _log.Info($"    -> {o}");
            }
            catch (Exception ex)
            {
                fr.Errors.Add($"{name}: {ex.Message}");
                _log.Error($"  {name} failed: {ex}");
            }
        }

        Document Open(string file)
        {
            var path = ModelPathUtils.ConvertUserVisiblePathToModelPath(file);
            var opts = new OpenOptions { Audit = false };
            var info = BasicFileInfo.Extract(file);
            if (info.IsWorkshared)
            {
                // Never touch the central model: detach, keep worksets, load them all so exports have geometry.
                opts.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;
                opts.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));
            }
            return _app.OpenDocumentFile(path, opts);
        }
    }
}
