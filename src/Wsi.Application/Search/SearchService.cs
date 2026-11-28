using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application.Search;

public sealed record Hit(Guid Id, double Score);

/// <summary>Search use cases (X-2): item search with ItemQuery and global search with code recognition.</summary>
public sealed class SearchService(CatalogModel model)
{
    private readonly SnapshotBuilder _builder = new();

    private SearchSnapshot Snapshot() => _builder.Build(model);

    public (int Total, List<Hit> Hits) SearchItems(ItemQuery q, int limit, int offset)
    {
        SearchSnapshot s = Snapshot();
        List<ItemDoc> matches = Filter(s, q, out Dictionary<Guid, double> scores);
        Comparison<ItemDoc> cmp = BuildComparer(q, scores, s);
        matches.Sort(cmp);
        List<Hit> hits = matches.Skip(offset).Take(limit)
            .Select(d => new Hit(d.Id, Math.Round(scores.GetValueOrDefault(d.Id), 4))).ToList();
        return (matches.Count, hits);
    }

    public (List<Hit> Items, List<Hit> Locations, List<Hit> Projects, (string Kind, Guid Id)? Code) Global(string? text, int limit)
    {
        SearchSnapshot s = Snapshot();
        List<Hit> items = new();
        List<Hit> locs = new();
        List<Hit> projs = new();
        (string, Guid)? code = null;
        if (string.IsNullOrWhiteSpace(text)) return (items, locs, projs, null);

        ItemQuery q = new() { Text = text };
        List<ItemDoc> matches = Filter(s, q, out Dictionary<Guid, double> scores);
        matches.Sort(BuildComparer(q, scores, s));
        items = matches.Take(limit).Select(d => new Hit(d.Id, Math.Round(scores[d.Id], 4))).ToList();
        locs = Rank(s.Locations, s.LocationPostings, text, limit);
        projs = Rank(s.Projects, s.ProjectPostings, text, limit);

        if (ShortCodes.TryParseScan(text, out string? kind, out string scode))
        {
            string[] order = kind is null ? ["L", "P", "I"] : [kind];
            foreach (string k in order)
                if (s.Codes.TryGetValue((k, scode), out Guid id))
                {
                    code = (k switch { "L" => "location", "P" => "project", _ => "item" }, id);
                    break;
                }
        }
        return (items, locs, projs, code);
    }

    private static List<Hit> Rank(EntityDoc[] docs, Postings postings, string text, int limit)
    {
        List<string> tokens = SearchText.QueryTokens(text);
        if (tokens.Count == 0) return [];
        Dictionary<int, double>? acc = postings.MatchAll(tokens);
        if (acc is null) return [];
        string n = SearchText.N(text).Trim();
        return acc.Select(kv => (Doc: docs[kv.Key], Score: kv.Value + (docs[kv.Key].NameN.StartsWith(n, StringComparison.Ordinal) ? 5 : 0)))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Doc.NameN, Comparer<string>.Create(NaturalComparer.CompareKeys))
            .ThenBy(x => x.Doc.Id)
            .Take(limit).Select(x => new Hit(x.Doc.Id, Math.Round(x.Score, 4))).ToList();
    }

    private static List<ItemDoc> Filter(SearchSnapshot s, ItemQuery q, out Dictionary<Guid, double> scores)
    {
        scores = new Dictionary<Guid, double>();
        IEnumerable<ItemDoc> source = s.Items;
        List<string> tokens = SearchText.QueryTokens(q.Text);
        if (tokens.Count > 0)
        {
            Dictionary<int, double>? acc = s.ItemPostings.MatchAll(tokens);
            if (acc is null) return [];
            string n = SearchText.N(q.Text).Trim();
            List<ItemDoc> found = new(acc.Count);
            foreach ((int idx, double sc) in acc)
            {
                ItemDoc d = s.Items[idx];
                scores[d.Id] = sc + (d.NameN.StartsWith(n, StringComparison.Ordinal) ? 5 : 0);
                found.Add(d);
            }
            source = found;
        }

        HashSet<Guid>? cats = null, locs = null;
        if (q.CategoryIds.Count > 0) cats = Expand(q.CategoryIds, q.IncludeSubcategories, s.CategoryChildren);
        if (q.LocationIds.Count > 0) locs = Expand(q.LocationIds, q.IncludeSublocations, s.LocationChildren);

        return source.Where(d =>
        {
            if (cats is not null && (d.CategoryId is null || !cats.Contains(d.CategoryId.Value))) return false;
            if (locs is not null && !d.LocationIds.Overlaps(locs)) return false;
            if (q.TagIds.Count > 0)
            {
                if (q.TagMode == "any" ? !q.TagIds.Any(d.TagIds.Contains) : !q.TagIds.All(d.TagIds.Contains)) return false;
            }
            if (q.Conditions.Count > 0)
            {
                bool ok = d.TrackingMode == "unit" ? d.InstanceConditions.Overlaps(q.Conditions) : d.Condition != null && q.Conditions.Contains(d.Condition);
                if (!ok) return false;
            }
            if (q.TrackingMode != null && d.TrackingMode != q.TrackingMode) return false;
            if (!StockOk(q.Stock, d)) return false;
            if (q.HasPhoto is { } hp && d.HasPhoto != hp) return false;
            if (q.HasFiles is { } hf && d.HasFiles != hf) return false;
            if (q.IsDraft is { } dr && d.IsDraft != dr) return false;
            if (q.HasLocation is { } hl && (d.LocationIds.Count > 0) != hl) return false;
            if (q.HasCategory is { } hc && (d.CategoryId != null) != hc) return false;
            if (q.ProjectIds.Count > 0 && !d.ProjectIds.Overlaps(q.ProjectIds)) return false;
            foreach (AttrCondition cond in q.Attributes)
                if (!AttrOk(s, d, cond)) return false;
            return true;
        }).ToList();
    }

    private static bool StockOk(string mode, ItemDoc d) => mode switch
    {
        "in_stock" => d.Total > 0,
        "out_of_stock" => d.Total == 0,
        "low" => d.Low,
        "negative" => d.Negative,
        "incoming" => d.Incoming > 0,
        _ => true,
    };

    private static HashSet<Guid> Expand(IEnumerable<Guid> roots, bool descendants, Dictionary<Guid, List<Guid>> children)
    {
        HashSet<Guid> set = new(roots);
        if (!descendants) return set;
        Stack<Guid> stack = new(set);
        while (stack.Count > 0)
            if (children.TryGetValue(stack.Pop(), out List<Guid>? kids))
                foreach (Guid k in kids)
                    if (set.Add(k)) stack.Push(k);
        return set;
    }

    private static double? NumericOf(JsonObject v) =>
        v["base"] is JsonValue b && b.TryGetValue<double>(out double d) ? d
        : Dec.TryParse(v.Str("amount"), out decimal a, 18) ? Dec.Round12((double)a) : null;

    private static bool AttrOk(SearchSnapshot s, ItemDoc d, AttrCondition c)
    {
        if (!d.Attrs.TryGetValue(c.DefId, out JsonObject? v)) return false;
        s.Defs.TryGetValue(c.DefId, out DefRec? def);
        switch (c.Op)
        {
            case "range":
            {
                double? val = NumericOf(v);
                if (val is null) return false;
                decimal factor = c.UnitId is { } u && s.Units.TryGetValue(u, out UnitRec? unit) ? unit.Factor : 1m;
                if (c.Min is { } mn && val < Dec.BaseValue(mn, factor)) return false;
                if (c.Max is { } mx && val > Dec.BaseValue(mx, factor)) return false;
                return true;
            }
            case "eq":
            {
                string want = c.Value!;
                switch (def?.DataType)
                {
                    case "boolean": return v["bool"] is JsonValue b && b.TryGetValue<bool>(out bool bv) && bv == (want.ToLowerInvariant() == "true");
                    case "date": return v.Str("date") == want;
                    case "url": return string.Equals(v.Str("url"), want, StringComparison.OrdinalIgnoreCase);
                    case "enum": return v.Str("optionId") == want.ToLowerInvariant();
                    case "number" or "integer":
                    {
                        if (!Dec.TryParse(want, out decimal wd)) return false;
                        decimal factor = c.UnitId is { } u && s.Units.TryGetValue(u, out UnitRec? unit) ? unit.Factor : 1m;
                        double? val = NumericOf(v);
                        return val is not null && val == Dec.BaseValue(wd, factor);
                    }
                    default: return NaturalComparer.Key(v.Str("text") ?? "") == NaturalComparer.Key(want);
                }
            }
            case "in":
                return c.OptionIds.Any(o => AttributeValues.UsesOption(v, o));
            case "contains":
            {
                string hay = SearchText.N(v.Str("text") ?? v.Str("url"));
                return hay.Contains(SearchText.N(c.Text), StringComparison.Ordinal);
            }
            default:
                return false;
        }
    }

    private static Comparison<ItemDoc> BuildComparer(ItemQuery q, Dictionary<Guid, double> scores, SearchSnapshot s)
    {
        List<Comparison<ItemDoc>> steps = new();
        foreach (SortKey k in q.Sort)
        {
            int sign = k.Desc ? -1 : 1;
            switch (k.Field)
            {
                case "relevance":
                    steps.Add((a, b) => sign * scores.GetValueOrDefault(a.Id).CompareTo(scores.GetValueOrDefault(b.Id)));
                    break;
                case "name": steps.Add((a, b) => sign * NaturalComparer.CompareKeys(a.NameN, b.NameN)); break;
                case "createdAt": steps.Add((a, b) => sign * a.CreatedAt.CompareTo(b.CreatedAt)); break;
                case "updatedAt": steps.Add((a, b) => sign * a.UpdatedAt.CompareTo(b.UpdatedAt)); break;
                case "quantity": steps.Add((a, b) => sign * a.Total.CompareTo(b.Total)); break;
                case "category": steps.Add((a, b) => sign * NaturalComparer.CompareKeys(a.CategoryKey, b.CategoryKey)); break;
                case "location": steps.Add((a, b) => sign * NaturalComparer.CompareKeys(a.LocationKey, b.LocationKey)); break;
                case "attribute":
                {
                    Guid def = k.AttributeDefId!.Value;
                    steps.Add((a, b) =>
                    {
                        JsonObject? va = a.Attrs.GetValueOrDefault(def);
                        JsonObject? vb = b.Attrs.GetValueOrDefault(def);
                        if (va is null || vb is null) return va is null ? (vb is null ? 0 : 1) : -1; // missing values last
                        double? na = NumericOf(va);
                        double? nb = NumericOf(vb);
                        if (na is not null && nb is not null) return sign * na.Value.CompareTo(nb.Value);
                        return sign * string.CompareOrdinal(TextOf(va), TextOf(vb));
                    });
                    break;
                }
            }
        }
        steps.Add((a, b) => NaturalComparer.CompareKeys(a.NameN, b.NameN));
        steps.Add((a, b) => a.Id.CompareTo(b.Id));
        return (a, b) =>
        {
            foreach (Comparison<ItemDoc> st in steps)
            {
                int r = st(a, b);
                if (r != 0) return r;
            }
            return 0;
        };
    }

    private static string TextOf(JsonObject v) =>
        v.Str("text") ?? v.Str("url") ?? v.Str("date") ?? v.Str("optionId") ?? v.Str("amount") ?? "";
}
