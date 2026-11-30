using System.Text.Json.Nodes;

namespace Wsi.Domain;

public sealed record AttrCondition(Guid DefId, string Op, decimal? Min, decimal? Max, Guid? UnitId, string? Value,
    IReadOnlyList<Guid> OptionIds, string? Text);

public sealed record SortKey(string Field, bool Desc, Guid? AttributeDefId);

/// <summary>Filter/sort object of Server API section 7.2.</summary>
public sealed class ItemQuery
{
    public static readonly string[] SortFields = ["relevance", "name", "createdAt", "updatedAt", "quantity", "category", "location", "attribute"];
    public static readonly string[] StockModes = ["any", "in_stock", "out_of_stock", "low", "negative", "incoming"];

    public string? Text { get; set; }
    public List<Guid> CategoryIds { get; } = [];
    public bool IncludeSubcategories { get; set; } = true;
    public List<Guid> LocationIds { get; } = [];
    public bool IncludeSublocations { get; set; } = true;
    public List<Guid> TagIds { get; } = [];
    public string TagMode { get; set; } = "all";
    public List<string> Conditions { get; } = [];
    public string? TrackingMode { get; set; }
    public string Stock { get; set; } = "any";
    public bool? HasPhoto { get; set; }
    public bool? HasFiles { get; set; }
    public bool? IsDraft { get; set; }
    public bool? HasLocation { get; set; }
    public bool? HasCategory { get; set; }
    public List<Guid> ProjectIds { get; } = [];
    public List<AttrCondition> Attributes { get; } = [];
    public List<SortKey> Sort { get; } = [];

    public static (ItemQuery Query, Dictionary<string, string> Errors) Parse(JsonObject? o)
    {
        ItemQuery q = new();
        Dictionary<string, string> err = new();
        if (o is null) { q.Sort.Add(new SortKey("relevance", true, null)); return (q, err); }

        q.Text = NullIfBlank(o.Str("text"));
        if (o["text"] is { } tn && !tn.IsNull() && o.Str("text") is null) err["text"] = "must_be_string";
        Guids(o, "categoryIds", q.CategoryIds, err);
        Guids(o, "locationIds", q.LocationIds, err);
        Guids(o, "tagIds", q.TagIds, err);
        Guids(o, "projectIds", q.ProjectIds, err);
        q.IncludeSubcategories = o["includeSubcategories"].IsNull() || o.Bool("includeSubcategories", true);
        q.IncludeSublocations = o["includeSublocations"].IsNull() || o.Bool("includeSublocations", true);

        string? tm = o.Str("tagMode");
        if (tm != null) { if (tm is "all" or "any") q.TagMode = tm; else err["tagMode"] = "invalid_value"; }

        foreach (string c in o.Strings("conditions"))
        {
            if (Enums.Conditions.Contains(c)) q.Conditions.Add(c);
            else err["conditions"] = "invalid_value";
        }

        string? tr = o.Str("trackingMode");
        if (tr != null) { if (Enums.TrackingModes.Contains(tr)) q.TrackingMode = tr; else err["trackingMode"] = "invalid_value"; }

        string? st = o.Str("stock");
        if (st != null) { if (StockModes.Contains(st)) q.Stock = st; else err["stock"] = "invalid_value"; }

        q.HasPhoto = TriBool(o, "hasPhoto", err);
        q.HasFiles = TriBool(o, "hasFiles", err);
        q.IsDraft = TriBool(o, "isDraft", err);
        q.HasLocation = TriBool(o, "hasLocation", err);
        q.HasCategory = TriBool(o, "hasCategory", err);

        if (o["attributes"] is JsonArray attrs)
            foreach (JsonNode? n in attrs)
            {
                if (n is not JsonObject a) { err["attributes"] = "must_be_array_of_objects"; continue; }
                AttrCondition? cond = ParseAttr(a, err);
                if (cond != null) q.Attributes.Add(cond);
            }
        else if (!o["attributes"].IsNull()) err["attributes"] = "must_be_array";

        if (o["sort"] is JsonArray sort)
            foreach (JsonNode? n in sort)
            {
                if (n is not JsonObject s) { err["sort"] = "must_be_array_of_objects"; continue; }
                string? field = s.Str("field");
                string dir = s.Str("dir") ?? "asc";
                if (field is null || !SortFields.Contains(field) || dir is not ("asc" or "desc")) { err["sort"] = "invalid_sort_key"; continue; }
                Guid? defId = s.GuidOf("attributeDefId");
                if (field == "attribute" && defId is null) { err["sort"] = "attributeDefId_required"; continue; }
                q.Sort.Add(new SortKey(field, dir == "desc", defId));
            }
        else if (!o["sort"].IsNull()) err["sort"] = "must_be_array";
        if (q.Sort.Count == 0) q.Sort.Add(new SortKey("relevance", true, null));
        return (q, err);
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static bool? TriBool(JsonObject o, string key, Dictionary<string, string> err)
    {
        if (o[key].IsNull()) return null;
        if (o[key] is JsonValue v && v.TryGetValue<bool>(out bool b)) return b;
        err[key] = "must_be_boolean";
        return null;
    }

    private static void Guids(JsonObject o, string key, List<Guid> into, Dictionary<string, string> err)
    {
        if (o[key].IsNull()) return;
        if (o[key] is not JsonArray a) { err[key] = "must_be_array"; return; }
        foreach (JsonNode? n in a)
            if (n is JsonValue v && v.TryGetValue<string>(out string? s) && Guid.TryParse(s, out Guid g)) into.Add(g);
            else err[key] = "invalid_uuid";
    }

    private static AttrCondition? ParseAttr(JsonObject a, Dictionary<string, string> err)
    {
        Guid? def = a.GuidOf("attributeDefId");
        string? op = a.Str("op");
        if (def is null || op is null) { err["attributes"] = "attributeDefId_and_op_required"; return null; }
        Guid? unit = a.GuidOf("unitId");
        switch (op)
        {
            case "range":
            {
                decimal? min = null, max = null;
                if (a["min"] is not null && !a["min"].IsNull())
                { if (Dec.TryParse(a.Str("min"), out decimal d, 18)) min = d; else { err["attributes"] = "invalid_min"; return null; } }
                if (a["max"] is not null && !a["max"].IsNull())
                { if (Dec.TryParse(a.Str("max"), out decimal d, 18)) max = d; else { err["attributes"] = "invalid_max"; return null; } }
                if (min is null && max is null) { err["attributes"] = "min_or_max_required"; return null; }
                return new AttrCondition(def.Value, op, min, max, unit, null, [], null);
            }
            case "eq":
            {
                JsonNode? raw = a["value"];
                string? value = raw switch
                {
                    JsonValue v when v.TryGetValue<string>(out string? s) => s,
                    JsonValue v when v.TryGetValue<bool>(out bool b) => b ? "true" : "false",
                    _ => null,
                };
                if (value is null) { err["attributes"] = "value_required"; return null; }
                return new AttrCondition(def.Value, op, null, null, unit, value, [], null);
            }
            case "in":
            {
                List<Guid> ids = a.Guids("optionIds");
                if (ids.Count == 0) { err["attributes"] = "optionIds_required"; return null; }
                return new AttrCondition(def.Value, op, null, null, null, null, ids, null);
            }
            case "contains":
            {
                string? t = a.Str("text");
                if (string.IsNullOrEmpty(t)) { err["attributes"] = "text_required"; return null; }
                return new AttrCondition(def.Value, op, null, null, null, null, [], t);
            }
            default:
                err["attributes"] = "unknown_op";
                return null;
        }
    }
}
