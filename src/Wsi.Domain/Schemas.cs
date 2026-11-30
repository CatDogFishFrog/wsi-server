using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Wsi.Domain;

public enum FieldKind
{
    Name, Short, Long, Url, Uuid, Bool, Int, Decimal, Date, Enum, StringArray, UuidArray,
    Links, Price, LastPrice, CustomFields, Attributes, Options, Object, Timestamp,
}

/// <summary>Description of one entity field (Server API section 5).</summary>
public sealed class FieldSpec
{
    public required string Name { get; init; }
    public required FieldKind Kind { get; init; }
    public bool Required { get; init; }
    public bool Nullable { get; init; }
    public bool Immutable { get; init; }
    public bool ServerWritten { get; init; }
    public string[]? Values { get; init; }
    public Func<JsonNode?>? Default { get; init; }

    public JsonNode? MakeDefault()
    {
        if (Default != null) return Default();
        return Kind switch
        {
            FieldKind.StringArray or FieldKind.UuidArray or FieldKind.Links or FieldKind.CustomFields or FieldKind.Options => new JsonArray(),
            FieldKind.Attributes => new JsonObject(),
            FieldKind.Bool => false,
            _ => null,
        };
    }
}

public sealed class EntitySchema
{
    public required string Type { get; init; }
    public required IReadOnlyList<FieldSpec> Fields { get; init; }
    private Dictionary<string, FieldSpec>? _map;
    public FieldSpec? Find(string name) => (_map ??= Fields.ToDictionary(f => f.Name))!.GetValueOrDefault(name);
}

public static class Enums
{
    public static readonly string[] TrackingModes = ["quantity", "unit"];
    public static readonly string[] Conditions = ["new", "used", "working", "faulty", "in_repair", "for_parts"];
    public static readonly string[] DataTypes = ["text", "number", "integer", "boolean", "enum", "multi_enum", "date", "url"];
    public static readonly string[] LinkKinds = ["shop", "datasheet", "manual", "other"];
    public static readonly string[] InstanceStatuses = ["active", "retired"];
    public static readonly string[] ProjectStatuses = ["planned", "active", "paused", "done", "archived"];
    public static readonly string[] PurchaseStatuses = ["to_buy", "ordered", "received", "cancelled"];
    public static readonly string[] PurchaseSources = ["manual", "low_stock", "project_shortage"];
    public static readonly string[] OwnerTypes = ["item", "instance", "location", "project"];
    public static readonly string[] StockKinds = ["in", "out", "move", "count", "to_project", "from_project"];
    public static readonly string[] InReasons = ["purchase", "found", "other"];
    public static readonly string[] OutReasons = ["used", "lost", "broken", "discarded", "other"];
}

public static class Schemas
{
    private static FieldSpec F(string name, FieldKind kind, bool req = false, bool nullable = false, bool imm = false,
        string[]? values = null, Func<JsonNode?>? def = null, bool server = false) => new()
    {
        Name = name, Kind = kind, Required = req, Nullable = nullable, Immutable = imm, Values = values,
        Default = def, ServerWritten = server,
    };

    private static FieldSpec Srv(string name, FieldKind kind, bool nullable = true, Func<JsonNode?>? def = null) =>
        F(name, kind, nullable: nullable, server: true, def: def);

    private static readonly EntitySchema CategorySchema = new()
    {
        Type = EntityTypes.Category,
        Fields =
        [
            F("name", FieldKind.Name, req: true), F("parentId", FieldKind.Uuid, req: true, nullable: true),
            F("aliases", FieldKind.StringArray), F("defaultTrackingMode", FieldKind.Enum, nullable: true, values: Enums.TrackingModes),
            F("defaultUomId", FieldKind.Uuid, nullable: true),
        ],
    };

    private static readonly EntitySchema AttributeDefSchema = new()
    {
        Type = EntityTypes.AttributeDef,
        Fields =
        [
            F("categoryId", FieldKind.Uuid, req: true), F("name", FieldKind.Name, req: true),
            F("dataType", FieldKind.Enum, req: true, imm: true, values: Enums.DataTypes),
            F("dimensionId", FieldKind.Uuid, nullable: true, imm: true), F("defaultUnitId", FieldKind.Uuid, nullable: true),
            F("options", FieldKind.Options), F("isKey", FieldKind.Bool), F("sortOrder", FieldKind.Int, req: true),
        ],
    };

    private static readonly EntitySchema UomSchema = new()
    {
        Type = EntityTypes.Uom,
        Fields = [F("symbol", FieldKind.Name, req: true), F("name", FieldKind.Name, req: true), F("allowFraction", FieldKind.Bool)],
    };

    private static readonly EntitySchema TagSchema = new()
    {
        Type = EntityTypes.Tag, Fields = [F("name", FieldKind.Name, req: true)],
    };

    private static readonly EntitySchema ItemSchema = new()
    {
        Type = EntityTypes.Item,
        Fields =
        [
            F("name", FieldKind.Name, req: true), F("aliases", FieldKind.StringArray),
            F("categoryId", FieldKind.Uuid, nullable: true), F("tagIds", FieldKind.UuidArray),
            F("trackingMode", FieldKind.Enum, req: true, imm: true, values: Enums.TrackingModes),
            F("uomId", FieldKind.Uuid, nullable: true), F("minStock", FieldKind.Decimal, nullable: true),
            F("reorderQuantity", FieldKind.Decimal, nullable: true),
            F("condition", FieldKind.Enum, nullable: true, values: Enums.Conditions),
            F("manufacturer", FieldKind.Short, nullable: true), F("mpn", FieldKind.Short, nullable: true),
            F("notes", FieldKind.Long, nullable: true), F("links", FieldKind.Links),
            F("lastPrice", FieldKind.LastPrice, nullable: true), F("attributes", FieldKind.Attributes),
            F("customFields", FieldKind.CustomFields), F("relatedItemIds", FieldKind.UuidArray),
            F("isDraft", FieldKind.Bool), Srv("shortCode", FieldKind.Short),
        ],
    };

    private static readonly EntitySchema InstanceSchema = new()
    {
        Type = EntityTypes.Instance,
        Fields =
        [
            F("itemId", FieldKind.Uuid, req: true, imm: true), F("serialNumber", FieldKind.Short, nullable: true),
            F("condition", FieldKind.Enum, nullable: true, values: Enums.Conditions),
            F("locationId", FieldKind.Uuid, nullable: true), F("projectId", FieldKind.Uuid, nullable: true),
            F("acquiredOn", FieldKind.Date, nullable: true), F("price", FieldKind.Price, nullable: true),
            F("warrantyUntil", FieldKind.Date, nullable: true), F("notes", FieldKind.Long, nullable: true),
            F("status", FieldKind.Enum, values: Enums.InstanceStatuses, def: () => "active"),
            F("retiredOn", FieldKind.Date, nullable: true),
        ],
    };

    private static readonly EntitySchema LocationSchema = new()
    {
        Type = EntityTypes.Location,
        Fields =
        [
            F("name", FieldKind.Name, req: true), F("parentId", FieldKind.Uuid, req: true, nullable: true),
            F("kind", FieldKind.Short, nullable: true), F("description", FieldKind.Long, nullable: true),
            Srv("shortCode", FieldKind.Short),
        ],
    };

    private static readonly EntitySchema ProjectSchema = new()
    {
        Type = EntityTypes.Project,
        Fields =
        [
            F("name", FieldKind.Name, req: true), F("description", FieldKind.Long, nullable: true),
            F("status", FieldKind.Enum, values: Enums.ProjectStatuses, def: () => "planned"),
            F("tagIds", FieldKind.UuidArray), Srv("startedAt", FieldKind.Timestamp), Srv("finishedAt", FieldKind.Timestamp),
            Srv("shortCode", FieldKind.Short),
        ],
    };

    private static readonly EntitySchema ProjectLineSchema = new()
    {
        Type = EntityTypes.ProjectLine,
        Fields =
        [
            F("projectId", FieldKind.Uuid, req: true, imm: true), F("itemId", FieldKind.Uuid, req: true, imm: true),
            F("plannedQuantity", FieldKind.Decimal, nullable: true),
            Srv("assignedQuantity", FieldKind.Decimal, nullable: false, def: () => "0"),
            F("note", FieldKind.Long, nullable: true),
        ],
    };

    private static readonly EntitySchema PurchaseLineSchema = new()
    {
        Type = EntityTypes.PurchaseLine,
        Fields =
        [
            F("itemId", FieldKind.Uuid, nullable: true), F("title", FieldKind.Short, nullable: true),
            F("quantity", FieldKind.Decimal, req: true), F("unitPrice", FieldKind.Price, nullable: true),
            F("store", FieldKind.Short, nullable: true), F("url", FieldKind.Url, nullable: true),
            F("orderRef", FieldKind.Short, nullable: true), F("note", FieldKind.Long, nullable: true),
            F("status", FieldKind.Enum, values: Enums.PurchaseStatuses, def: () => "to_buy"),
            F("orderedOn", FieldKind.Date, nullable: true), F("expectedOn", FieldKind.Date, nullable: true),
            F("receivedOn", FieldKind.Date, nullable: true), F("destinationLocationId", FieldKind.Uuid, nullable: true),
            F("projectId", FieldKind.Uuid, nullable: true),
            F("source", FieldKind.Enum, values: Enums.PurchaseSources, def: () => "manual"),
        ],
    };

    private static readonly EntitySchema AttachmentSchema = new()
    {
        Type = EntityTypes.Attachment,
        Fields =
        [
            F("ownerType", FieldKind.Enum, imm: true, values: Enums.OwnerTypes), F("ownerId", FieldKind.Uuid, imm: true),
            F("fileName", FieldKind.Name, imm: true), Srv("mimeType", FieldKind.Short), Srv("sizeBytes", FieldKind.Int),
            Srv("sha256", FieldKind.Short), Srv("width", FieldKind.Int), Srv("height", FieldKind.Int),
            Srv("hasThumbnail", FieldKind.Bool, nullable: false, def: () => false),
            F("title", FieldKind.Short, nullable: true), F("caption", FieldKind.Long, nullable: true),
            F("isMain", FieldKind.Bool), F("sortOrder", FieldKind.Int, def: () => 0),
        ],
    };

    private static readonly EntitySchema SavedViewSchema = new()
    {
        Type = EntityTypes.SavedView,
        Fields =
        [
            F("name", FieldKind.Name, req: true), F("query", FieldKind.Object, req: true),
            F("sortOrder", FieldKind.Int, def: () => 0),
        ],
    };

    private static readonly EntitySchema DimensionSchema = new()
    {
        Type = EntityTypes.Dimension,
        Fields = [Srv("name", FieldKind.Short, false), Srv("baseUnitId", FieldKind.Uuid)],
    };

    private static readonly EntitySchema MeasureUnitSchema = new()
    {
        Type = EntityTypes.MeasureUnit,
        Fields =
        [
            Srv("dimensionId", FieldKind.Uuid, false), Srv("symbol", FieldKind.Short, false),
            Srv("name", FieldKind.Short, false), Srv("factor", FieldKind.Decimal, false),
        ],
    };

    private static readonly EntitySchema StockEntrySchema = new()
    {
        Type = EntityTypes.StockEntry,
        Fields = [Srv("itemId", FieldKind.Uuid, false), Srv("locationId", FieldKind.Uuid), Srv("quantity", FieldKind.Decimal, false)],
    };

    private static readonly EntitySchema StockOperationSchema = new()
    {
        Type = EntityTypes.StockOperation,
        Fields =
        [
            Srv("itemId", FieldKind.Uuid, false), Srv("kind", FieldKind.Short, false), Srv("quantity", FieldKind.Decimal, false),
            Srv("fromLocationId", FieldKind.Uuid), Srv("toLocationId", FieldKind.Uuid), Srv("locationId", FieldKind.Uuid),
            Srv("projectId", FieldKind.Uuid), Srv("instanceId", FieldKind.Uuid), Srv("purchaseLineId", FieldKind.Uuid),
            Srv("reason", FieldKind.Short), Srv("note", FieldKind.Long), Srv("previousQuantity", FieldKind.Decimal),
            Srv("occurredAt", FieldKind.Timestamp, false), Srv("recordedAt", FieldKind.Timestamp, false),
            Srv("deviceName", FieldKind.Short), Srv("origin", FieldKind.Short, false),
        ],
    };

    private static readonly Dictionary<string, EntitySchema> Map = new[]
    {
        CategorySchema, AttributeDefSchema, UomSchema, TagSchema, ItemSchema, InstanceSchema, LocationSchema,
        ProjectSchema, ProjectLineSchema, PurchaseLineSchema, AttachmentSchema, SavedViewSchema, DimensionSchema,
        MeasureUnitSchema, StockEntrySchema, StockOperationSchema,
    }.ToDictionary(s => s.Type);

    public static EntitySchema Get(string type) => Map[type];
    public static EntitySchema? Find(string type) => Map.GetValueOrDefault(type);
}

public sealed class ValidationResult
{
    public JsonObject Values { get; } = new();
    public Dictionary<string, string> Errors { get; } = new();
    public bool Ok => Errors.Count == 0;
}

/// <summary>Structural validation of client-supplied field values (Server API sections 2.7 and 5).</summary>
public static class SchemaValidator
{
    private static readonly Regex Currency = new("^[A-Z]{3}$", RegexOptions.Compiled);

    public static ValidationResult Validate(EntitySchema schema, JsonObject fields, bool create)
    {
        ValidationResult res = new();
        foreach ((string key, JsonNode? node) in fields)
        {
            FieldSpec? spec = schema.Find(key);
            if (spec is null) { res.Errors[key] = "unknown_field"; continue; }
            if (spec.ServerWritten) { res.Errors[key] = "server_managed"; continue; }
            (bool ok, JsonNode? value, string? err) = Check(spec, node);
            if (!ok) res.Errors[key] = err!;
            else res.Values[key] = value;
        }
        if (create)
            foreach (FieldSpec spec in schema.Fields)
                if (spec.Required && !spec.ServerWritten && !res.Errors.ContainsKey(spec.Name))
                    if (!res.Values.ContainsKey(spec.Name) || (res.Values[spec.Name] is null && !spec.Nullable))
                        res.Errors[spec.Name] = "required";
        return res;
    }

    /// <summary>Fills missing fields with defaults so that nullable fields are always present in responses.</summary>
    public static void ApplyDefaults(EntitySchema schema, JsonObject data)
    {
        foreach (FieldSpec spec in schema.Fields)
            if (!data.ContainsKey(spec.Name))
                data[spec.Name] = spec.MakeDefault();
    }

    private static (bool ok, JsonNode? value, string? error) Check(FieldSpec spec, JsonNode? node)
    {
        if (node.IsNull())
        {
            if (spec.Nullable) return (true, null, null);
            return spec.Kind switch
            {
                FieldKind.StringArray or FieldKind.UuidArray or FieldKind.Links or FieldKind.CustomFields or FieldKind.Options
                    => (true, new JsonArray(), null),
                FieldKind.Attributes => (true, new JsonObject(), null),
                _ => (false, null, "cannot_be_null"),
            };
        }
        switch (spec.Kind)
        {
            case FieldKind.Name:
            {
                if (!TryStr(node, out string s)) return Bad("must_be_string");
                s = s.Trim();
                return s.Length is >= 1 and <= 200 ? Ok(s) : Bad(s.Length == 0 ? "required" : "too_long");
            }
            case FieldKind.Short:
            {
                if (!TryStr(node, out string s)) return Bad("must_be_string");
                s = s.Trim();
                if (s.Length > 200) return Bad("too_long");
                return Ok(s.Length == 0 ? null : s);
            }
            case FieldKind.Url:
            {
                if (!TryStr(node, out string s)) return Bad("must_be_string");
                s = s.Trim();
                if (s.Length > 2000) return Bad("too_long");
                return Ok(s.Length == 0 ? null : s);
            }
            case FieldKind.Long:
            {
                if (!TryStr(node, out string s)) return Bad("must_be_string");
                if (s.Length > 100_000) return Bad("too_long");
                return Ok(s.Length == 0 ? null : s);
            }
            case FieldKind.Uuid:
                return TryStr(node, out string g) && Guid.TryParse(g, out Guid guid) ? Ok(Fmt.G(guid)) : Bad("invalid_uuid");
            case FieldKind.Bool:
                return node is JsonValue bv && bv.TryGetValue<bool>(out bool b) ? Ok(b) : Bad("must_be_boolean");
            case FieldKind.Int:
                return node is JsonValue iv && iv.TryGetValue<long>(out long l) ? Ok(l) : Bad("must_be_integer");
            case FieldKind.Decimal:
                return TryStr(node, out string ds) && Dec.TryParse(ds, out decimal d) ? Ok(Dec.Format(d)) : Bad("invalid_decimal");
            case FieldKind.Date:
                return TryStr(node, out string dt) && Fmt.TryParseDate(dt, out _) ? Ok(dt) : Bad("invalid_date");
            case FieldKind.Timestamp:
                return TryStr(node, out string ts) && Fmt.TryParseTs(ts, out _) ? Ok(ts) : Bad("invalid_timestamp");
            case FieldKind.Enum:
                return TryStr(node, out string e) && spec.Values!.Contains(e) ? Ok(e) : Bad("invalid_value");
            case FieldKind.StringArray:
                return CheckStringArray(node);
            case FieldKind.UuidArray:
                return CheckUuidArray(node);
            case FieldKind.Links:
                return CheckLinks(node);
            case FieldKind.Price:
                return CheckPrice(node, false);
            case FieldKind.LastPrice:
                return CheckPrice(node, true);
            case FieldKind.CustomFields:
                return CheckCustomFields(node);
            case FieldKind.Options:
                return CheckOptions(node);
            case FieldKind.Attributes:
                return node is JsonObject ao && ao.All(kv => Guid.TryParse(kv.Key, out _) && (kv.Value is null || kv.Value is JsonObject))
                    ? Ok(ao.DeepClone()) : Bad("must_be_object_of_attribute_values");
            case FieldKind.Object:
                return node is JsonObject ? Ok(node.DeepClone()) : Bad("must_be_object");
            default:
                return Bad("unsupported");
        }
    }

    private static (bool, JsonNode?, string?) Ok(JsonNode? v) => (true, v, null);
    private static (bool, JsonNode?, string?) Ok(string? v) => (true, v is null ? null : JsonValue.Create(v), null);
    private static (bool, JsonNode?, string?) Ok(bool v) => (true, JsonValue.Create(v), null);
    private static (bool, JsonNode?, string?) Ok(long v) => (true, JsonValue.Create(v), null);
    private static (bool, JsonNode?, string?) Bad(string e) => (false, null, e);

    private static bool TryStr(JsonNode? n, out string s)
    {
        s = "";
        if (n is JsonValue v && v.TryGetValue<string>(out string? x) && x is not null) { s = x; return true; }
        return false;
    }

    private static (bool, JsonNode?, string?) CheckStringArray(JsonNode? node)
    {
        if (node is not JsonArray a) return Bad("must_be_array");
        if (a.Count > 50) return Bad("too_many");
        List<string> list = new();
        foreach (JsonNode? n in a)
        {
            if (!TryStr(n, out string s)) return Bad("must_be_array_of_strings");
            s = s.Trim();
            if (s.Length is 0 or > 200) return Bad("invalid_element_length");
            if (!list.Contains(s)) list.Add(s);
        }
        return Ok(JsonX.ArrayOf(list));
    }

    private static (bool, JsonNode?, string?) CheckUuidArray(JsonNode? node)
    {
        if (node is not JsonArray a) return Bad("must_be_array");
        if (a.Count > 100) return Bad("too_many");
        List<Guid> list = new();
        foreach (JsonNode? n in a)
        {
            if (!TryStr(n, out string s) || !Guid.TryParse(s, out Guid g)) return Bad("invalid_uuid");
            if (!list.Contains(g)) list.Add(g);
        }
        return Ok(JsonX.ArrayOf(list));
    }

    private static (bool, JsonNode?, string?) CheckLinks(JsonNode? node)
    {
        if (node is not JsonArray a) return Bad("must_be_array");
        if (a.Count > 50) return Bad("too_many");
        JsonArray res = new();
        foreach (JsonNode? n in a)
        {
            if (n is not JsonObject o) return Bad("must_be_array_of_objects");
            string label = o.Str("label")?.Trim() ?? "";
            string? url = o.Str("url")?.Trim();
            string? kind = o.Str("kind");
            if (label.Length > 200) return Bad("label_too_long");
            if (string.IsNullOrEmpty(url) || url.Length > 2000) return Bad("invalid_url");
            if (kind is null || !Enums.LinkKinds.Contains(kind)) return Bad("invalid_kind");
            res.Add(new JsonObject { ["label"] = label, ["url"] = url, ["kind"] = kind });
        }
        return Ok(res);
    }

    private static (bool, JsonNode?, string?) CheckPrice(JsonNode? node, bool withDate)
    {
        if (node is not JsonObject o) return Bad("must_be_object");
        string? amount = o.Str("amount");
        string? cur = o.Str("currency");
        if (!Dec.TryParse(amount, out decimal d)) return Bad("invalid_amount");
        if (cur is null || !Currency.IsMatch(cur)) return Bad("invalid_currency");
        JsonObject res = new() { ["amount"] = Dec.Format(d), ["currency"] = cur };
        if (withDate)
        {
            string? date = o.Str("date");
            if (date != null && !Fmt.TryParseDate(date, out _)) return Bad("invalid_date");
            res["date"] = date;
        }
        return Ok(res);
    }

    private static (bool, JsonNode?, string?) CheckCustomFields(JsonNode? node)
    {
        if (node is not JsonArray a) return Bad("must_be_array");
        if (a.Count > 100) return Bad("too_many");
        JsonArray res = new();
        foreach (JsonNode? n in a)
        {
            if (n is not JsonObject o) return Bad("must_be_array_of_objects");
            string? name = o.Str("name")?.Trim();
            string value = o.Str("value") ?? "";
            if (string.IsNullOrEmpty(name) || name.Length > 200 || value.Length > 200) return Bad("invalid_custom_field");
            res.Add(new JsonObject { ["name"] = name, ["value"] = value });
        }
        return Ok(res);
    }

    private static (bool, JsonNode?, string?) CheckOptions(JsonNode? node)
    {
        if (node is not JsonArray a) return Bad("must_be_array");
        if (a.Count > 1000) return Bad("too_many");
        JsonArray res = new();
        HashSet<Guid> ids = new();
        foreach (JsonNode? n in a)
        {
            if (n is not JsonObject o) return Bad("must_be_array_of_objects");
            Guid? id = o.GuidOf("id");
            string? label = o.Str("label")?.Trim();
            long? order = o.Long("sortOrder");
            if (id is null || !ids.Add(id.Value)) return Bad("invalid_or_duplicate_option_id");
            if (string.IsNullOrEmpty(label) || label.Length > 200) return Bad("invalid_option_label");
            if (order is null) return Bad("invalid_option_sortOrder");
            res.Add(new JsonObject { ["id"] = Fmt.G(id.Value), ["label"] = label, ["sortOrder"] = order.Value });
        }
        return Ok(res);
    }
}
