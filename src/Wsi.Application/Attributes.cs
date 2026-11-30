using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Validation and normalisation of item attribute values (Server API sections 5.7, 6.4).</summary>
public static class AttributeValues
{
    /// <summary>Validates one value; returns the clean value to store (with <c>base</c> for numbers) or an error code.</summary>
    public static (JsonObject? value, string? error) Normalize(Entity def, JsonObject raw, IReadOnlyDictionary<Guid, Entity> units)
    {
        string? dataType = def.Data.Str("dataType");
        switch (dataType)
        {
            case "text":
            {
                string? t = raw.Str("text");
                if (t is null || t.Length > 2000) return (null, "invalid_text");
                return (new JsonObject { ["text"] = t }, null);
            }
            case "number" or "integer":
            {
                string? amountText = raw.Str("amount");
                if (!Dec.TryParse(amountText, out decimal amount)) return (null, "invalid_amount");
                if (dataType == "integer" && !Dec.IsInteger(amount)) return (null, "must_be_integer");
                Guid? dim = def.Data.GuidOf("dimensionId");
                Guid? unitId = raw.GuidOf("unitId");
                double? baseValue = null;
                if (dim is null)
                {
                    if (unitId is not null) return (null, "unit_not_allowed");
                }
                else
                {
                    if (unitId is null) return (null, "unit_required");
                    if (!units.TryGetValue(unitId.Value, out Entity? unit) || !unit.Live || unit.Data.GuidOf("dimensionId") != dim)
                        return (null, "unit_not_in_dimension");
                    decimal factor = unit.Data.Dec("factor") ?? 1m;
                    baseValue = Dec.BaseValue(amount, factor);
                }
                JsonObject o = new()
                {
                    ["amount"] = Dec.Format(amount), ["unitId"] = JsonX.FromGuid(unitId),
                    ["base"] = baseValue is null ? null : JsonValue.Create(baseValue.Value),
                };
                return (o, null);
            }
            case "boolean":
                return raw["bool"] is JsonValue v && v.TryGetValue<bool>(out bool b)
                    ? (new JsonObject { ["bool"] = b }, null) : (null, "invalid_bool");
            case "enum":
            {
                Guid? opt = raw.GuidOf("optionId");
                if (opt is null || !OptionIds(def).Contains(opt.Value)) return (null, "unknown_option");
                return (new JsonObject { ["optionId"] = Fmt.G(opt.Value) }, null);
            }
            case "multi_enum":
            {
                if (raw["optionIds"] is not JsonArray) return (null, "invalid_optionIds");
                List<string> rawIds = raw.Strings("optionIds");
                if (rawIds.Count != raw.Arr("optionIds")!.Count || rawIds.Any(x => !Guid.TryParse(x, out _)))
                    return (null, "invalid_optionIds");
                List<Guid> ids = raw.Guids("optionIds").Distinct().ToList();
                HashSet<Guid> valid = OptionIds(def);
                if (ids.Any(i => !valid.Contains(i))) return (null, "unknown_option");
                return (new JsonObject { ["optionIds"] = JsonX.ArrayOf(ids) }, null);
            }
            case "date":
            {
                string? d = raw.Str("date");
                return Fmt.TryParseDate(d, out _) ? (new JsonObject { ["date"] = d }, null) : (null, "invalid_date");
            }
            case "url":
            {
                string? u = raw.Str("url");
                return u is { Length: > 0 and <= 2000 } && Uri.TryCreate(u, UriKind.Absolute, out Uri? uri) &&
                       (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    ? (new JsonObject { ["url"] = u }, null) : (null, "invalid_url");
            }
            default:
                return (null, "unsupported_data_type");
        }
    }

    public static HashSet<Guid> OptionIds(Entity def)
    {
        HashSet<Guid> set = new();
        if (def.Data["options"] is JsonArray a)
            foreach (JsonNode? n in a)
                if (n is JsonObject o && o.GuidOf("id") is { } id) set.Add(id);
        return set;
    }

    /// <summary>True when the attribute value of an item references the given option.</summary>
    public static bool UsesOption(JsonObject? value, Guid optionId)
    {
        if (value is null) return false;
        if (value.GuidOf("optionId") == optionId) return true;
        return value.Guids("optionIds").Contains(optionId);
    }
}
