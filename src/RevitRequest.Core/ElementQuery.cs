using System.Globalization;
using System.Text.RegularExpressions;
using RevitRequest.Shared;

namespace RevitRequest.Core;

/// <summary>
/// Offline query over an exported elements.json: no Revit needed once the model has been read once.
/// Filter syntax (--where, repeatable, all must match):
///   Name=Value   Name!=Value   Name~contains   Name>number   Name<number   Name?  (has a non-empty value)
/// Name can be Id, UniqueId, Category, Family, Type, Level or any parameter (type params are "Type: Name").
/// </summary>
public static class ElementQuery
{
    static readonly Regex Condition = new(@"^(?<name>.+?)\s*(?<op>!=|=|~|>|<|\?)\s*(?<value>.*)$");

    public static List<ElementRow> Filter(IEnumerable<ElementRow> rows, ICollection<string> categories, IEnumerable<string> where)
    {
        var preds = where.Select(Parse).ToList();
        return rows.Where(r => (categories.Count == 0 || categories.Contains(r.Category, StringComparer.OrdinalIgnoreCase))
                               && preds.All(p => p(r))).ToList();
    }

    public static string Field(ElementRow r, string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "id": return r.Id.ToString(CultureInfo.InvariantCulture);
            case "uniqueid": return r.UniqueId;
            case "category": return r.Category;
            case "family": return r.Family;
            case "type": return r.Type;
            case "level": return r.Level;
        }
        if (r.Parameters.TryGetValue(name, out var v)) return v;
        // case-insensitive fallback
        foreach (var kv in r.Parameters) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return null;
    }

    static Func<ElementRow, bool> Parse(string expr)
    {
        var m = Condition.Match(expr.Trim());
        if (!m.Success) throw new UsageException($"Bad --where '{expr}'. Use Name=Value, Name!=Value, Name~text, Name>n, Name<n or Name?");
        var name = m.Groups["name"].Value.Trim();
        var op = m.Groups["op"].Value;
        var value = m.Groups["value"].Value.Trim();
        var cmp = StringComparison.OrdinalIgnoreCase;
        return op switch
        {
            "=" => r => string.Equals(Field(r, name) ?? "", value, cmp),
            "!=" => r => !string.Equals(Field(r, name) ?? "", value, cmp),
            "~" => r => (Field(r, name) ?? "").Contains(value, cmp),
            "?" => r => !string.IsNullOrEmpty(Field(r, name)),
            ">" => r => Number(Field(r, name)) is { } n && Number(value) is { } x && n > x,
            "<" => r => Number(Field(r, name)) is { } n && Number(value) is { } x && n < x,
            _ => throw new UsageException(op),
        };
    }

    /// <summary>Leading number of a Revit display string, e.g. "2400 mm" → 2400, "1.25 m²" → 1.25.</summary>
    public static double? Number(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = Regex.Match(s, @"-?\d+(?:[.,]\d+)?");
        return m.Success && double.TryParse(m.Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
