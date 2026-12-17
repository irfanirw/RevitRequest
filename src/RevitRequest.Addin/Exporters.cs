using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using RevitRequest.Shared;

namespace RevitRequest.Addin
{
    public static class Exporters
    {
        public static IEnumerable<string> Ifc(Document doc, ExportJob job, string dir, string baseName)
        {
            var opts = new IFCExportOptions { ExportBaseQuantities = true };
            if (!string.IsNullOrEmpty(job.IfcVersion))
            {
                if (!Enum.TryParse(job.IfcVersion, true, out IFCVersion v))
                    throw new ArgumentException($"Unknown IFC version '{job.IfcVersion}'. Valid: {string.Join(", ", Enum.GetNames(typeof(IFCVersion)))}");
                opts.FileVersion = v;
            }
            var view = Find3DView(doc, job.View3DName);
            if (view != null) opts.FilterViewId = view.Id;

            // IFC export must run inside a transaction; roll it back so the model is untouched.
            using (var t = new Transaction(doc, "RevitRequest IFC export"))
            {
                t.Start();
                if (!doc.Export(dir, baseName + ".ifc", opts)) throw new InvalidOperationException("Revit reported IFC export failure.");
                t.RollBack();
            }
            return Existing(Path.Combine(dir, baseName + ".ifc"));
        }

        public static IEnumerable<string> Nwc(Document doc, ExportJob job, string dir, string baseName)
        {
            if (!OptionalFunctionalityUtils.IsNavisworksExporterAvailable())
                throw new InvalidOperationException(
                    "Navisworks exporter not installed. Install the free 'Navisworks NWC Export Utility' for this Revit version from Autodesk.");

            var opts = new NavisworksExportOptions
            {
                ExportScope = NavisworksExportScope.Model,
                ExportLinks = false,
                ConvertElementProperties = true,
                Coordinates = NavisworksCoordinates.Shared,
                ExportRoomGeometry = false,
            };
            var view = Find3DView(doc, job.View3DName);
            if (view != null)
            {
                opts.ExportScope = NavisworksExportScope.View;
                opts.ViewId = view.Id;
            }
            doc.Export(dir, baseName + ".nwc", opts);
            return Existing(Path.Combine(dir, baseName + ".nwc"));
        }

        public static IEnumerable<string> Pdf(Document doc, ExportJob job, string dir, string baseName)
        {
            var views = PrintableViews(doc, job);
            Directory.CreateDirectory(dir);
            var before = Snapshot(dir, "*.pdf");
            var opts = new PDFExportOptions
            {
                Combine = job.PdfCombine,
                FileName = baseName,          // used when Combine = true
                HideCropBoundaries = true,
                HideScopeBoxes = true,
                HideReferencePlane = true,
                HideUnreferencedViewTags = true,
                ZoomType = ZoomType.Zoom,
                ZoomPercentage = 100,
                PaperFormat = ExportPaperFormat.Default, // use each sheet's title block size
            };
            if (!doc.Export(dir, views.Select(v => v.Id).ToList(), opts))
                throw new InvalidOperationException("Revit reported PDF export failure.");
            return NewFiles(dir, "*.pdf", before);
        }

        public static IEnumerable<string> Dwg(Document doc, ExportJob job, string dir, string baseName)
        {
            var views = PrintableViews(doc, job);
            Directory.CreateDirectory(dir);
            var before = Snapshot(dir, "*.dwg");
            DWGExportOptions opts;
            if (!string.IsNullOrEmpty(job.DwgSetupName))
                opts = DWGExportOptions.GetPredefinedOptions(doc, job.DwgSetupName)
                       ?? throw new ArgumentException($"DWG export setup '{job.DwgSetupName}' not found in model.");
            else
                opts = new DWGExportOptions();
            opts.MergedViews = true; // one self-contained DWG per sheet (no xref files)

            if (!doc.Export(dir, baseName, views.Select(v => v.Id).ToList(), opts))
                throw new InvalidOperationException("Revit reported DWG export failure.");
            return NewFiles(dir, "*.dwg", before);
        }

        // --- helpers ---------------------------------------------------------------------

        public static ModelSheets SheetList(Document doc)
        {
            var result = new ModelSheets { ExportedAt = DateTime.Now };
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                         .Where(s => !s.IsPlaceholder && s.CanBePrinted)
                         .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase))
            {
                result.Sheets.Add(new SheetRow
                {
                    Number = s.SheetNumber,
                    Name = s.Name,
                    Revision = s.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION)?.AsString() ?? "",
                });
            }
            foreach (var set in new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)).Cast<ViewSheetSet>()
                         .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                var row = new SheetSetRow { Name = set.Name };
                foreach (View v in set.Views)
                    row.Items.Add(v is ViewSheet vs ? vs.SheetNumber : "View: " + v.Name);
                result.SheetSets.Add(row);
            }
            return result;
        }

        static IList<View> PrintableViews(Document doc, ExportJob job)
        {
            List<View> views;
            if (!string.IsNullOrEmpty(job.ViewSetName))
            {
                var set = new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)).Cast<ViewSheetSet>()
                    .FirstOrDefault(s => string.Equals(s.Name, job.ViewSetName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ArgumentException($"View/Sheet set '{job.ViewSetName}' not found.");
                views = set.Views.Cast<View>().ToList();
            }
            else
            {
                views = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .Where(s => !s.IsPlaceholder && s.CanBePrinted)
                    .Where(s => job.Sheets == null || job.Sheets.Count == 0 || job.Sheets.Any(p => Match(s.SheetNumber, p)))
                    .OrderBy(s => s.SheetNumber, StringComparer.OrdinalIgnoreCase)
                    .Cast<View>().ToList();
            }
            if (views.Count == 0) throw new InvalidOperationException("No printable sheets/views matched.");
            return views;
        }

        static bool Match(string value, string pattern) =>
            pattern.EndsWith("*")
                ? value.StartsWith(pattern.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)
                : string.Equals(value, pattern, StringComparison.OrdinalIgnoreCase);

        static View3D Find3DView(Document doc, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                       .FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"3D view '{name}' not found.");
        }

        static HashSet<string> Snapshot(string dir, string pattern) =>
            new HashSet<string>(Directory.GetFiles(dir, pattern).Select(f => f + "|" + File.GetLastWriteTimeUtc(f).Ticks));

        static IEnumerable<string> NewFiles(string dir, string pattern, HashSet<string> before) =>
            Directory.GetFiles(dir, pattern).Where(f => !before.Contains(f + "|" + File.GetLastWriteTimeUtc(f).Ticks)).OrderBy(f => f).ToList();

        static IEnumerable<string> Existing(string path) =>
            File.Exists(path) ? new[] { path } : throw new InvalidOperationException($"Expected output not created: {path}");
    }
}
