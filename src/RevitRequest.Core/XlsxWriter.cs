using ClosedXML.Excel;
using RevitRequest.Shared;

namespace RevitRequest.Core;

public static class XlsxWriter
{
    static readonly string[] Fixed = ["Id", "UniqueId", "Category", "Family", "Type", "Level"];

    /// <summary>Summary sheet + one sheet per category (columns = union of that category's parameters).</summary>
    public static void Write(string path, IReadOnlyList<ElementRow> rows, string source, IReadOnlyList<string> columns = null)
    {
        using var wb = new XLWorkbook();
        var groups = rows.GroupBy(r => r.Category ?? "").OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();

        var summary = wb.Worksheets.Add("Summary");
        summary.Cell(1, 1).Value = "Source";
        summary.Cell(1, 2).Value = source;
        summary.Cell(2, 1).Value = "Elements";
        summary.Cell(2, 2).Value = rows.Count;
        summary.Cell(4, 1).Value = "Category";
        summary.Cell(4, 2).Value = "Count";
        summary.Range(4, 1, 4, 2).Style.Font.Bold = true;

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Summary" };
        var line = 5;
        foreach (var g in groups)
        {
            var list = g.ToList();
            var sheetName = SheetName(g.Key, usedNames);
            summary.Cell(line, 1).Value = g.Key;
            summary.Cell(line, 2).Value = list.Count;
            summary.Cell(line, 1).SetHyperlink(new XLHyperlink($"'{sheetName}'!A1"));
            line++;

            var cols = columns is { Count: > 0 }
                ? new[] { "Id" }.Concat(columns.Where(c => !c.Equals("Id", StringComparison.OrdinalIgnoreCase))).ToList()
                : Fixed.Concat(list.SelectMany(r => r.Parameters.Keys).Distinct()
                        .OrderBy(k => k.StartsWith("Type: ") ? 1 : 0).ThenBy(k => k, StringComparer.OrdinalIgnoreCase)).ToList();

            var ws = wb.Worksheets.Add(sheetName);
            var data = new object[list.Count + 1][];
            data[0] = cols.Cast<object>().ToArray();
            for (var i = 0; i < list.Count; i++)
                data[i + 1] = cols.Select(c => (object)Cell(ElementQuery.Field(list[i], c))).ToArray();
            ws.Cell(1, 1).InsertData(data);
            var header = ws.Range(1, 1, 1, cols.Count);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#DDEBF7");
            ws.SheetView.FreezeRows(1);
            ws.Range(1, 1, list.Count + 1, cols.Count).SetAutoFilter();
            ws.Columns(1, Math.Min(cols.Count, 40)).AdjustToContents(1, Math.Min(list.Count + 1, 200), 8, 60);
        }
        summary.Columns(1, 2).AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        wb.SaveAs(path);
    }

    /// <summary>RevCode tables: one sheet per ctx.Table(...).</summary>
    public static void WriteTables(string path, IEnumerable<RevCodeTable> tables)
    {
        using var wb = new XLWorkbook();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tables)
        {
            var ws = wb.Worksheets.Add(SheetName(t.Name, used));
            var width = Math.Max(t.Headers?.Count ?? 0, t.Rows?.Select(r => r.Count).DefaultIfEmpty(0).Max() ?? 0);
            if (width == 0) continue;
            var data = new List<object[]>();
            if (t.Headers is { Count: > 0 }) data.Add(t.Headers.Cast<object>().ToArray());
            foreach (var r in t.Rows ?? new List<List<string>>()) data.Add(r.Select(Cell).ToArray());
            ws.Cell(1, 1).InsertData(data);
            if (t.Headers is { Count: > 0 })
            {
                var header = ws.Range(1, 1, 1, width);
                header.Style.Font.Bold = true;
                header.Style.Fill.BackgroundColor = XLColor.FromHtml("#DDEBF7");
                ws.SheetView.FreezeRows(1);
                if (data.Count > 1) ws.Range(1, 1, data.Count, width).SetAutoFilter();
            }
            ws.Columns(1, Math.Min(width, 40)).AdjustToContents(1, Math.Min(data.Count, 200), 8, 60);
        }
        if (!wb.Worksheets.Any()) wb.Worksheets.Add("Empty");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        wb.SaveAs(path);
    }

    // Keep plain numbers as numbers so Excel can sum/sort them; keep codes like "007" as text.
    static object Cell(string v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        var leadingZeroCode = v.Length > 1 && v[0] == '0' && v[1] != '.';
        return !leadingZeroCode && double.TryParse(v, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : v;
    }

    static string SheetName(string name, HashSet<string> used)
    {
        var clean = new string((string.IsNullOrWhiteSpace(name) ? "(none)" : name).Select(c => "[]:*?/\\".Contains(c) ? '_' : c).ToArray()).Trim('\'');
        if (clean.Length > 31) clean = clean[..31];
        var candidate = clean;
        for (var i = 2; !used.Add(candidate); i++)
        {
            var suffix = $" ({i})";
            candidate = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return candidate;
    }
}
