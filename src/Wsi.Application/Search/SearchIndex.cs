using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application.Search;

/// <summary>Inverted index: token form -> (document, weight) postings, plus helpers for prefix and fuzzy lookup.</summary>
public sealed class Postings
{
    private readonly Dictionary<string, List<(int Doc, int W)>> _map = new(StringComparer.Ordinal);
    private string[] _sorted = [];
    private Dictionary<int, string[]> _byLength = new();


    public void Add(int doc, Dictionary<string, int> tokens)
    {
        foreach (var (t, w) in tokens)
        {
            if (!_map.TryGetValue(t, out var l)) _map[t] = l = [];
            l.Add((doc, w));
        }
    }

    public void Seal()
    {
        _sorted = _map.Keys.ToArray();
        Array.Sort(_sorted, StringComparer.Ordinal);
        _byLength = _sorted.GroupBy(s => s.Length).ToDictionary(g => g.Key, g => g.ToArray());
    }

    /// <summary>Best score per document for one query token (candidates q and T(q)), or empty when nothing matches.</summary>
    public Dictionary<int, double> Match(string q)
    {
        var best = new Dictionary<int, double>();
        void Put(int doc, double s)
        {
            if (!best.TryGetValue(doc, out var cur) || s > cur) best[doc] = s;
        }
        var cands = new List<string> { q };
        var t = SearchText.T(q);
        if (t != q) cands.Add(t);
        foreach (var c in cands)
        {
            if (_map.TryGetValue(c, out var exact))
                foreach (var (doc, w) in exact) Put(doc, w * SearchText.ExactFactor);
            var i = LowerBound(c);
            for (; i < _sorted.Length && _sorted[i].StartsWith(c, StringComparison.Ordinal); i++)
                if (_sorted[i].Length != c.Length)
                    foreach (var (doc, w) in _map[_sorted[i]]) Put(doc, w * SearchText.PrefixFactor);
            var limit = SearchText.FuzzyLimit(c.Length);
            if (limit == 0) continue;
            for (var len = c.Length - limit; len <= c.Length + limit; len++)
            {
                if (!_byLength.TryGetValue(len, out var tokens)) continue;
                foreach (var tok in tokens)
                    if (SearchText.Osa(c, tok, limit) <= limit)
                        foreach (var (doc, w) in _map[tok]) Put(doc, w * SearchText.FuzzyFactor);
            }
        }
        return best;
    }

    private int LowerBound(string prefix)
    {
        int lo = 0, hi = _sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (string.CompareOrdinal(_sorted[mid], prefix) < 0) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>AND over query tokens; returns doc -> summed score.</summary>
    public Dictionary<int, double>? MatchAll(IReadOnlyList<string> queryTokens)
    {
        Dictionary<int, double>? acc = null;
        foreach (var q in queryTokens)
        {
            var m = Match(q);
            if (acc is null) acc = m;
            else
            {
                var next = new Dictionary<int, double>();
                foreach (var (doc, s) in acc)
                    if (m.TryGetValue(doc, out var s2)) next[doc] = s + s2;
                acc = next;
            }
            if (acc.Count == 0) break;
        }
        return acc;
    }
}

public sealed class TokenBag
{
    public Dictionary<string, int> Weights { get; } = new(StringComparer.Ordinal);

    public void Add(string? text, int weight)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var t in SearchText.IndexTokens(text))
        {
            Bump(t, weight);
            var tr = SearchText.T(t);
            if (tr != t) Bump(tr, weight);
        }
    }

    private void Bump(string t, int w)
    {
        if (!Weights.TryGetValue(t, out var cur) || w > cur) Weights[t] = w;
    }
}

public sealed class ItemDoc
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public string NameN { get; init; } = "";
    public TokenBag Tokens { get; init; } = new();
    public string TrackingMode { get; init; } = "quantity";
    public Guid? CategoryId { get; init; }
    public string CategoryKey { get; init; } = "";
    public Guid[] TagIds { get; init; } = [];
    public string? Condition { get; init; }
    public HashSet<string> InstanceConditions { get; init; } = [];
    public bool IsDraft { get; init; }
    public decimal Total { get; init; }
    public decimal Incoming { get; init; }
    public bool Low { get; init; }
    public bool Negative { get; init; }
    public HashSet<Guid> LocationIds { get; init; } = [];
    public string LocationKey { get; init; } = "";
    public bool HasPhoto { get; init; }
    public bool HasFiles { get; init; }
    public HashSet<Guid> ProjectIds { get; init; } = [];
    public Dictionary<Guid, JsonObject> Attrs { get; init; } = new();
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
}

public sealed class EntityDoc
{
    public Guid Id { get; init; }
    public string NameN { get; init; } = "";
    public TokenBag Tokens { get; init; } = new();
}

/// <summary>Immutable search snapshot; safe for concurrent queries.</summary>
public sealed class SearchSnapshot
{
    public required ItemDoc[] Items { get; init; }
    public required Postings ItemPostings { get; init; }
    public required EntityDoc[] Locations { get; init; }
    public required Postings LocationPostings { get; init; }
    public required EntityDoc[] Projects { get; init; }
    public required Postings ProjectPostings { get; init; }
    public required Dictionary<Guid, CatRec> Categories { get; init; }
    public required Dictionary<Guid, List<Guid>> CategoryChildren { get; init; }
    public required Dictionary<Guid, List<Guid>> LocationChildren { get; init; }
    public required Dictionary<Guid, DefRec> Defs { get; init; }
    public required Dictionary<Guid, UnitRec> Units { get; init; }
    public required Dictionary<(string Kind, string Code), Guid> Codes { get; init; }
}

/// <summary>Builds snapshots from the model, recomputing only dirty item documents (8).</summary>
public sealed class SnapshotBuilder
{
    private readonly Dictionary<Guid, ItemDoc> _docs = new();
    private SearchSnapshot? _last;
    private EntityDoc[] _locDocs = [];
    private EntityDoc[] _projDocs = [];
    private Postings? _locPostings, _projPostings;

    public SearchSnapshot Build(CatalogModel m)
    {
        lock (m.Gate)
        {
            if (_last is not null && !m.DirtyAll && !m.DirtyProjects && m.DirtyItems.Count == 0) return _last;
            var catKeys = new Dictionary<Guid, string>();
            var locKeys = new Dictionary<Guid, string>();
            if (m.DirtyAll) _docs.Clear();
            foreach (var id in m.RemovedItems) _docs.Remove(id);

            var stockBy = m.Stock.Values.ToLookup(s => s.ItemId);
            var instBy = m.Instances.Values.ToLookup(s => s.ItemId);
            var attBy = m.Attachments.Values.ToLookup(s => s.ItemId);
            var purBy = m.Purchases.Values.ToLookup(s => s.ItemId);
            var lineBy = m.Lines.Values.ToLookup(s => s.ItemId);

            var toBuild = m.DirtyAll ? m.Items.Keys.ToList() : m.DirtyItems.Where(m.Items.ContainsKey).ToList();
            foreach (var id in toBuild)
                _docs[id] = BuildItem(m, m.Items[id], stockBy[id], instBy[id], attBy[id], purBy[id], lineBy[id], catKeys, locKeys);
            var docs = _docs.Values.ToArray();
            var itemPostings = new Postings();
            for (var i = 0; i < docs.Length; i++) itemPostings.Add(i, docs[i].Tokens.Weights);
            itemPostings.Seal();

            if (m.DirtyAll || m.DirtyProjects || _locPostings is null)
            {
                _locDocs = m.Locations.Values.Select(l => LocDoc(l)).ToArray();
                _projDocs = m.Projects.Values.Select(p => ProjDoc(p, m)).ToArray();
                _locPostings = new Postings();
                for (var i = 0; i < _locDocs.Length; i++) _locPostings.Add(i, _locDocs[i].Tokens.Weights);
                _locPostings.Seal();
                _projPostings = new Postings();
                for (var i = 0; i < _projDocs.Length; i++) _projPostings.Add(i, _projDocs[i].Tokens.Weights);
                _projPostings.Seal();
            }

            var codes = new Dictionary<(string, string), Guid>();
            foreach (var l in m.Locations.Values) if (l.ShortCode is not null) codes[("L", l.ShortCode)] = l.Id;
            foreach (var p in m.Projects.Values) if (p.ShortCode is not null) codes[("P", p.ShortCode)] = p.Id;
            foreach (var it in m.Items.Values) if (it.ShortCode is not null) codes[("I", it.ShortCode)] = it.Id;

            var catChildren = new Dictionary<Guid, List<Guid>>();
            foreach (var c in m.Categories.Values)
                if (c.ParentId is { } p) (catChildren.TryGetValue(p, out var l) ? l : catChildren[p] = []).Add(c.Id);
            var locChildren = new Dictionary<Guid, List<Guid>>();
            foreach (var c in m.Locations.Values)
                if (c.ParentId is { } p) (locChildren.TryGetValue(p, out var l) ? l : locChildren[p] = []).Add(c.Id);

            m.ClearDirty();
            return _last = new SearchSnapshot
            {
                Items = docs, ItemPostings = itemPostings, Locations = _locDocs, LocationPostings = _locPostings!,
                Projects = _projDocs, ProjectPostings = _projPostings!, Categories = new(m.Categories),
                CategoryChildren = catChildren, LocationChildren = locChildren, Defs = new(m.Defs), Units = new(m.Units), Codes = codes,
            };
        }
    }

    private static string Path<T>(Guid? id, Dictionary<Guid, T> all, Func<T, string> name, Func<T, Guid?> parent,
        Dictionary<Guid, string> cache)
    {
        if (id is null || !all.TryGetValue(id.Value, out var cur)) return "";
        if (cache.TryGetValue(id.Value, out var cached)) return cached;
        var parts = new List<string>();
        var guard = 0;
        var node = cur;
        while (node is not null && guard++ < 1000)
        {
            parts.Add(name(node));
            var p = parent(node);
            node = p is not null && all.TryGetValue(p.Value, out var next) ? next : default;
        }
        parts.Reverse();
        return cache[id.Value] = string.Join("\u0001", parts);
    }

    private static ItemDoc BuildItem(CatalogModel m, ItemRec item, IEnumerable<StockRec> stock, IEnumerable<InstRec> inst,
        IEnumerable<AttRec> atts, IEnumerable<PurRec> purchases, IEnumerable<LineRec> lines,
        Dictionary<Guid, string> catKeys, Dictionary<Guid, string> locKeys)
    {
        var bag = new TokenBag();
        bag.Add(item.Name, 10);
        foreach (var a in item.Aliases) bag.Add(a, 8);
        bag.Add(item.Mpn, 8);
        foreach (var t in item.TagIds) if (m.Tags.TryGetValue(t, out var tag)) bag.Add(tag.Name, 5);
        if (item.CategoryId is { } cid && m.Categories.TryGetValue(cid, out var cat))
        {
            bag.Add(cat.Name, 4);
            foreach (var a in cat.Aliases) bag.Add(a, 4);
        }
        bag.Add(item.Manufacturer, 3);
        bag.Add(item.Notes, 1);
        foreach (var (n, v) in item.CustomFields) { bag.Add(n, 3); bag.Add(v, 3); }
        var attrs = new Dictionary<Guid, JsonObject>();
        foreach (var (defId, value) in item.Attrs)
        {
            attrs[defId] = value;
            if (!m.Defs.TryGetValue(defId, out var def)) continue;
            switch (def.DataType)
            {
                case "text": bag.Add(value.Str("text"), 3); break;
                case "url": bag.Add(value.Str("url"), 3); break;
                case "date": bag.Add(value.Str("date"), 3); break;
                case "enum":
                    if (value.GuidOf("optionId") is { } o && def.OptionLabels.TryGetValue(o, out var lbl)) bag.Add(lbl, 3);
                    break;
                case "multi_enum":
                    foreach (var oid in value.Guids("optionIds"))
                        if (def.OptionLabels.TryGetValue(oid, out var l2)) bag.Add(l2, 3);
                    break;
                case "number" or "integer":
                {
                    var amount = value.Str("amount");
                    bag.Add(amount, 3);
                    if (value.GuidOf("unitId") is { } uid && m.Units.TryGetValue(uid, out var unit))
                    {
                        bag.Add(unit.Symbol, 3);
                        bag.Add(amount + unit.Symbol, 3);
                    }
                    break;
                }
            }
        }

        var stockList = stock.ToList();
        var instList = inst.ToList();
        var active = instList.Where(i => i.Status == "active").ToList();
        var locs = new HashSet<Guid>();
        foreach (var s in stockList) if (s.LocationId is { } l && s.Qty != 0) locs.Add(l);
        foreach (var i in active) if (i.LocationId is { } l) locs.Add(l);
        var locNames = new HashSet<Guid>();
        foreach (var l in locs)
        {
            var cur = (Guid?)l;
            var guard = 0;
            while (cur is not null && m.Locations.TryGetValue(cur.Value, out var lr) && guard++ < 1000)
            {
                if (!locNames.Add(lr.Id)) break;
                bag.Add(lr.Name, 3);
                cur = lr.ParentId;
            }
        }
        var firstLoc = locs.Select(l => Path(l, m.Locations, x => x.Name, x => x.ParentId, locKeys))
            .Select(p => NaturalComparer.Key(p.Replace('\u0001', '/'))).OrderBy(x => x, Comparer<string>.Create(NaturalComparer.CompareKeys)).FirstOrDefault() ?? "";

        var total = item.TrackingMode == "unit" ? active.Count : stockList.Sum(s => s.Qty);
        var incoming = purchases.Where(p => p.Status == "ordered").Sum(p => p.Qty);
        var attList = atts.ToList();
        var catKey = item.CategoryId is null ? "" : NaturalComparer.Key(Path(item.CategoryId, m.Categories, x => x.Name, x => x.ParentId, catKeys).Replace('\u0001', '/'));
        return new ItemDoc
        {
            Id = item.Id, Name = item.Name, NameN = SearchText.N(item.Name), Tokens = bag, TrackingMode = item.TrackingMode,
            CategoryId = item.CategoryId, CategoryKey = catKey, TagIds = item.TagIds, Condition = item.Condition,
            InstanceConditions = active.Where(i => i.Condition != null).Select(i => i.Condition!).ToHashSet(),
            IsDraft = item.IsDraft, Total = total, Incoming = incoming,
            Low = item.MinStock is { } ms && total <= ms, Negative = stockList.Any(s => s.Qty < 0),
            LocationIds = locs, LocationKey = firstLoc,
            HasPhoto = attList.Any(a => a.Mime != null && a.Mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)),
            HasFiles = attList.Count > 0, ProjectIds = lines.Where(l => l.Assigned != 0).Select(l => l.ProjectId).ToHashSet(),
            Attrs = attrs, CreatedAt = item.CreatedAt, UpdatedAt = item.UpdatedAt,
        };
    }

    private static EntityDoc LocDoc(LocRec l)
    {
        var bag = new TokenBag();
        bag.Add(l.Name, 10);
        bag.Add(l.Kind, 4);
        bag.Add(l.Description, 1);
        return new EntityDoc { Id = l.Id, NameN = SearchText.N(l.Name), Tokens = bag };
    }

    private static EntityDoc ProjDoc(ProjRec p, CatalogModel m)
    {
        var bag = new TokenBag();
        bag.Add(p.Name, 10);
        foreach (var t in p.TagIds) if (m.Tags.TryGetValue(t, out var tag)) bag.Add(tag.Name, 5);
        bag.Add(p.Description, 1);
        return new EntityDoc { Id = p.Id, NameN = SearchText.N(p.Name), Tokens = bag };
    }
}
