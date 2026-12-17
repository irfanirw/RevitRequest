using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitRequest.Shared;

namespace RevitRequest.Addin
{
    public static class ElementExtractor
    {
        public static ModelElements Extract(Document doc, ExportJob job)
        {
            var set = new ModelElements { ExportedAt = DateTime.Now };
            var wanted = new HashSet<string>(job.Categories ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var typeParamCache = new Dictionary<long, Dictionary<string, string>>();
            var levelNames = new Dictionary<long, string>();

            foreach (var e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                var cat = e.Category;
                if (cat == null) continue;
                if (wanted.Count > 0) { if (!wanted.Contains(cat.Name)) continue; }
                else if (cat.CategoryType != CategoryType.Model || e.ViewSpecific) continue;

                var type = doc.GetElement(e.GetTypeId()) as ElementType;
                var rec = new ElementRow
                {
                    Id = IdValue(e.Id),
                    UniqueId = e.UniqueId,
                    Category = cat.Name,
                    Family = type?.FamilyName ?? "",
                    Type = type?.Name ?? "",
                    Level = LevelName(doc, e.LevelId, levelNames),
                };
                AddParams(rec.Parameters, e, "");

                if (job.IncludeTypeParameters && type != null)
                {
                    var tid = IdValue(type.Id);
                    if (!typeParamCache.TryGetValue(tid, out var tp))
                    {
                        tp = new Dictionary<string, string>();
                        AddParams(tp, type, "Type: ");
                        typeParamCache[tid] = tp;
                    }
                    foreach (var kv in tp) rec.Parameters[kv.Key] = kv.Value;
                }
                set.Elements.Add(rec);
            }
            return set;
        }

        static void AddParams(Dictionary<string, string> target, Element e, string prefix)
        {
            foreach (Parameter p in e.Parameters)
            {
                var name = p.Definition?.Name;
                if (string.IsNullOrEmpty(name)) continue;
                var key = prefix + name;
                for (var i = 2; target.ContainsKey(key); i++) key = $"{prefix}{name} ({i})"; // duplicate names exist (shared vs project params)
                target[key] = Value(p);
            }
        }

        static string Value(Parameter p)
        {
            if (!p.HasValue) return "";
            switch (p.StorageType)
            {
                case StorageType.String: return p.AsString() ?? "";
                case StorageType.Integer: return p.AsValueString() ?? p.AsInteger().ToString();
                case StorageType.Double: return p.AsValueString() ?? p.AsDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
                case StorageType.ElementId:
                    var vs = p.AsValueString();
                    if (!string.IsNullOrEmpty(vs)) return vs;
                    var el = p.Element?.Document?.GetElement(p.AsElementId());
                    return el?.Name ?? "";
                default: return "";
            }
        }

        static string LevelName(Document doc, ElementId id, Dictionary<long, string> cache)
        {
            if (id == null || id == ElementId.InvalidElementId) return "";
            var key = IdValue(id);
            if (!cache.TryGetValue(key, out var name)) cache[key] = name = doc.GetElement(id)?.Name ?? "";
            return name;
        }

        static long IdValue(ElementId id)
        {
#if REVIT2024_OR_GREATER
            return id.Value;
#else
            return id.IntegerValue;
#endif
        }
    }
}
