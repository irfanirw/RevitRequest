using System;
using System.IO;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using RevitRequest.Shared;

namespace RevitRequest.Addin
{
    /// <summary>
    /// Does nothing during normal Revit use. Only when Revit is started by the RevitRequest CLI
    /// (env var REVITREQUEST_JOB set) does it process the job headlessly and close Revit.
    /// </summary>
    public class App : IExternalApplication
    {
        string _jobPath;
        Logger _log;

        public Result OnStartup(UIControlledApplication app)
        {
            _jobPath = Environment.GetEnvironmentVariable(Names.JobEnvVar);
            if (string.IsNullOrEmpty(_jobPath) || !File.Exists(_jobPath))
                return Result.Succeeded;

            app.DialogBoxShowing += OnDialogBoxShowing;
            app.ControlledApplication.FailuresProcessing += OnFailuresProcessing;
            app.ControlledApplication.ApplicationInitialized += OnApplicationInitialized;
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;

        void OnApplicationInitialized(object sender, ApplicationInitializedEventArgs e)
        {
            var app = (Application)sender;
            ExportJob job = null;
            var result = new JobResult { Started = DateTime.Now, RevitVersion = app.VersionNumber };
            try
            {
                job = Json.Read<ExportJob>(_jobPath);
                _log = new Logger(string.IsNullOrEmpty(job.LogPath) ? Path.ChangeExtension(_jobPath, ".log") : job.LogPath);
                _log.Info($"Revit {app.VersionNumber} ({app.VersionBuild}) started job {_jobPath}");
                new JobRunner(app, job, _log).Run(result);
            }
            catch (Exception ex)
            {
                result.FatalError = ex.ToString();
                _log?.Error(ex.ToString());
            }
            finally
            {
                result.Finished = DateTime.Now;
                var resultPath = job != null && !string.IsNullOrEmpty(job.ResultPath)
                    ? job.ResultPath : Path.ChangeExtension(_jobPath, ".result.json");
                try { Json.Write(resultPath, result); } catch (Exception ex) { _log?.Error("Writing result: " + ex); }
                _log?.Info("Job finished.");

                if (job == null || job.ExitRevitWhenDone)
                {
                    try
                    {
                        new UIApplication(app).PostCommand(RevitCommandId.LookupPostableCommandId(PostableCommand.ExitRevit));
                    }
                    catch (Exception ex) { _log?.Error("Could not post ExitRevit (CLI will close Revit): " + ex.Message); }
                }
            }
        }

        // Auto-answer any modal dialog so an unattended run never hangs.
        void OnDialogBoxShowing(object sender, DialogBoxShowingEventArgs e)
        {
            _log?.Info($"Dialog suppressed: {e.DialogId}" + (e is TaskDialogShowingEventArgs td ? $" \"{td.Message}\"" : ""));
            try { e.OverrideResult(1); } catch { /* some dialogs cannot be overridden */ }
        }

        // Delete warnings; roll back on errors instead of showing the failure dialog.
        void OnFailuresProcessing(object sender, FailuresProcessingEventArgs e)
        {
            var fa = e.GetFailuresAccessor();
            var hasErrors = false;
            foreach (var m in fa.GetFailureMessages())
            {
                if (m.GetSeverity() == FailureSeverity.Warning) fa.DeleteWarning(m);
                else hasErrors = true;
            }
            e.SetProcessingResult(hasErrors ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue);
        }
    }

    public class Logger
    {
        readonly string _path;
        public Logger(string path)
        {
            _path = path;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        public void Info(string msg) => Write("INFO ", msg);
        public void Error(string msg) => Write("ERROR", msg);
        void Write(string level, string msg)
        {
            try { File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {msg}{Environment.NewLine}"); } catch { }
        }
    }
}
