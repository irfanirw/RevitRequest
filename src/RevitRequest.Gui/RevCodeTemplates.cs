namespace RevitRequest.Gui;

/// <summary>Starter scripts for the RevCode tab.</summary>
public static class RevCodeTemplates
{
    public static readonly (string Name, string Code)[] All =
    [
        ("Start here (how RevCode works)", """
            // RevCode runs this C# once per model, inside a hidden Revit session.
            //   doc  -> the open Autodesk.Revit.DB.Document (full Revit API)
            //   ctx  -> ctx.WriteLine(...)                         prints to the log and <model>.revcode.txt
            //           ctx.Table("Sheet", "Col A", "Col B").AddRow(a, b)  becomes a sheet in <model>.revcode.xlsx
            //           ctx.ModelPath, ctx.OutputDirectory, ctx.RevitVersion
            // Write plain statements (like below) or full classes with
            //   public static void Run(Document doc, RevCodeContext ctx)
            // Changes are thrown away unless "Save modified models as copies" is ticked.
            // F6 = check for errors, F5 = run on the models in the Export tab.

            var count = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
            ctx.WriteLine($"{doc.Title}: {count:N0} elements (Revit {ctx.RevitVersion})");
            """),

        ("Rooms → Excel", """
            var table = ctx.Table("Rooms", "Number", "Name", "Level", "Area (m²)");
            foreach (var room in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).Cast<SpatialElement>())
            {
                if (room.Area <= 0) continue; // unplaced or not enclosed
                var m2 = UnitUtils.ConvertFromInternalUnits(room.Area, UnitTypeId.SquareMeters);
                table.AddRow(room.Number, room.Name, room.Level?.Name, Math.Round(m2, 2));
            }
            ctx.WriteLine($"{table.Rows.Count} placed rooms");
            """),

        ("Count elements by category", """
            var table = ctx.Table("Categories", "Category", "Count");
            var groups = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .Where(e => e.Category != null && e.Category.CategoryType == CategoryType.Model)
                .GroupBy(e => e.Category.Name)
                .OrderByDescending(g => g.Count());
            foreach (var g in groups) table.AddRow(g.Key, g.Count());
            ctx.WriteLine($"{table.Rows.Count} categories");
            """),

        ("Find untagged doors", """
            var tagged = new HashSet<ElementId>(new FilteredElementCollector(doc)
                .OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
                .SelectMany(t => t.GetTaggedLocalElementIds()));

            var table = ctx.Table("Untagged doors", "Id", "Mark", "Level", "Family", "Type");
            foreach (var d in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Doors)
                         .WhereElementIsNotElementType().Cast<FamilyInstance>())
            {
                if (tagged.Contains(d.Id)) continue;
                table.AddRow(d.Id, d.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString(),
                    doc.GetElement(d.LevelId)?.Name, d.Symbol.FamilyName, d.Symbol.Name);
            }
            ctx.WriteLine($"{table.Rows.Count} untagged doors");
            """),

        ("Sheet list with revisions", """
            var table = ctx.Table("Sheets", "Number", "Name", "Current revision", "Revision date", "Views placed");
            foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                         .Where(s => !s.IsPlaceholder).OrderBy(s => s.SheetNumber))
            {
                var rev = doc.GetElement(s.GetCurrentRevision()) as Revision;
                table.AddRow(s.SheetNumber, s.Name, rev?.Description, rev?.RevisionDate, s.GetAllPlacedViews().Count);
            }
            """),

        ("Warnings report", """
            var table = ctx.Table("Warnings", "Severity", "Description", "Element Ids");
            foreach (var w in doc.GetWarnings())
                table.AddRow(w.GetSeverity(), w.GetDescriptionText(), string.Join(", ", w.GetFailingElements()));
            ctx.WriteLine($"{table.Rows.Count} warnings");
            """),

        ("Fill empty wall Comments (modifies model)", """
            // Tick "Save modified models as copies" to keep the result as <model>_RevCode.rvt.
            int changed = 0;
            using (var t = new Transaction(doc, "RevCode: fill wall comments"))
            {
                t.Start();
                foreach (var w in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).WhereElementIsNotElementType())
                {
                    var p = w.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                    if (p != null && !p.IsReadOnly && string.IsNullOrEmpty(p.AsString()))
                    {
                        p.Set("Checked by RevCode");
                        changed++;
                    }
                }
                t.Commit();
            }
            ctx.WriteLine($"Updated {changed} walls");
            """),

        ("Full class with helper methods", """
            // Full-code style: write any classes; RevCode calls the public static Run(Document, RevCodeContext).
            public class LevelsReport
            {
                public static void Run(Document doc, RevCodeContext ctx)
                {
                    var table = ctx.Table("Levels", "Name", "Elevation (mm)", "Elements on level");
                    foreach (var level in Levels(doc))
                        table.AddRow(level.Name, Math.Round(level.Elevation * 304.8), CountOn(doc, level));
                }

                static IEnumerable<Level> Levels(Document doc) =>
                    new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation);

                static int CountOn(Document doc, Level level) =>
                    new FilteredElementCollector(doc).WherePasses(new ElementLevelFilter(level.Id)).GetElementCount();
            }
            """),
    ];
}
