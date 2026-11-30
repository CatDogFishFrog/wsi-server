using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Generic create/update of entities (Server API section 4.3).</summary>
public sealed class UpsertCommand
{
    public async Task<Entity> ExecuteAsync(OpContext c, string type, Guid id, long? baseRev, JsonObject fields)
    {
        if (EntityTypes.ReadOnly.Contains(type))
            throw MutationException.Rejected(ErrorCodes.ReadOnlyEntity, $"Entity type {type} is managed by the server");
        EntityRules rules = c.Rules.For(type);
        EntitySchema schema = rules.Schema;
        Entity? existing = await c.Tx.GetAsync(type, id);
        Dictionary<string, string> errors = new();

        if (baseRev is null)
        {
            if (existing is not null)
                throw MutationException.Conflict(ErrorCodes.AlreadyExists, $"{type} {id} already exists",
                    new JsonObject { ["reason"] = ErrorCodes.AlreadyExists });
            if (!rules.CreatableViaUpsert)
                throw MutationException.Validation("entityType", "created_only_via_dedicated_endpoint");
            ValidationResult vr = SchemaValidator.Validate(schema, fields, true);
            if (!vr.Ok) throw MutationException.Validation($"Validation failed for {type}", vr.Errors);
            JsonObject data = new();
            Merge(data, vr.Values);
            SchemaValidator.ApplyDefaults(schema, data);
            await rules.ValidateAsync(c, null, data, vr.Values, errors);
            if (errors.Count > 0) throw MutationException.Validation($"Validation failed for {type}", errors);
            Entity pending = new() { Type = type, Id = id, Data = data };
            await rules.PrepareCreateAsync(c, data, pending);
            if (pending.ShortCode != null) data["shortCode"] = pending.ShortCode;
            Entity created = await c.Writer.CreateAsync(c, type, id, data, pending.ShortCode);
            await rules.AfterSaveAsync(c, null, created);
            return created;
        }

        if (existing is null || !existing.Live)
            throw MutationException.Rejected(ErrorCodes.NotFound, $"{type} {id} was not found");
        ValidationResult res = SchemaValidator.Validate(schema, fields, false);
        if (!res.Ok) throw MutationException.Validation($"Validation failed for {type}", res.Errors);
        foreach ((string key, JsonNode? value) in res.Values)
        {
            FieldSpec spec = schema.Find(key)!;
            if (spec.Immutable && !JsonX.Same(existing.Data[key], value))
                throw MutationException.Rejected(ErrorCodes.ImmutableField, $"Field {key} cannot be changed",
                    new JsonObject { ["field"] = key });
        }

        if (existing.Rev > baseRev.Value)
        {
            HashSet<string> changed = new();
            foreach (HistoryEntry h in await c.Tx.HistoryAfterAsync(type, id, baseRev.Value))
                foreach (JsonNode? ch in h.Changes)
                    if (ch is JsonObject co && co.Str("field") is { } f) changed.Add(f);
            List<string> conflicting = SubmittedFields(res.Values).Where(changed.Contains).ToList();
            if (conflicting.Count > 0)
                throw new MutationException("conflict", ErrorCodes.Conflict, "Fields were changed after baseRev",
                    new JsonObject { ["reason"] = "fields_changed" })
                {
                    ConflictingFields = JsonX.ArrayOf(conflicting), Current = existing.ToSyncData(),
                };
        }

        Entity before = existing.Clone();
        Merge(existing.Data, res.Values);
        await rules.ValidateAsync(c, before, existing.Data, res.Values, errors);
        if (errors.Count > 0) throw MutationException.Validation($"Validation failed for {type}", errors);
        if (JsonNode.DeepEquals(before.Data, existing.Data)) return existing;
        await c.Writer.UpdateAsync(c, before, existing);
        await rules.AfterSaveAsync(c, before, existing);
        return existing;
    }

    private static IEnumerable<string> SubmittedFields(JsonObject values)
    {
        foreach ((string k, JsonNode? v) in values)
        {
            if (k == "attributes" && v is JsonObject sub)
                foreach (KeyValuePair<string, JsonNode?> ak in sub) yield return $"attributes.{ak.Key}";
            else yield return k;
        }
    }

    private static void Merge(JsonObject target, JsonObject values)
    {
        foreach ((string k, JsonNode? v) in values)
        {
            if (k == "attributes" && v is JsonObject sub)
            {
                if (target["attributes"] is not JsonObject tgt) target["attributes"] = tgt = new JsonObject();
                foreach ((string ak, JsonNode? av) in sub)
                {
                    if (av is null) tgt.Remove(ak);
                    else tgt[ak] = av.DeepClone();
                }
            }
            else target[k] = v?.DeepClone();
        }
    }
}

/// <summary>Soft delete with cascade groups and restore (Server API sections 6.5, 10; S-10).</summary>
public sealed class TrashCommands
{
    public async Task<Entity> DeleteAsync(OpContext c, string type, Guid id)
    {
        if (EntityTypes.ReadOnly.Contains(type))
            throw MutationException.Rejected(ErrorCodes.ReadOnlyEntity, $"Entity type {type} is managed by the server");
        Entity? e = await c.Tx.GetAsync(type, id);
        if (e is null || e.Purged) throw MutationException.Rejected(ErrorCodes.NotFound, $"{type} {id} was not found");
        if (e.Deleted) return e;
        EntityRules rules = c.Rules.For(type);
        List<Entity> cascade = new();
        await rules.OnDeleteAsync(c, e, cascade);
        Guid group = Guid.NewGuid();

        Entity before = e.Clone();
        e.Deleted = true;
        e.TrashRoot = true;
        e.CascadeGroup = group;
        e.DeletedAt = c.Now;
        e.DeletedDevice = c.Actor.DeviceName;
        await c.Writer.UpdateAsync(c, before, e, "delete");

        foreach (Entity child in cascade.Where(x => x.Live).DistinctBy(x => (x.Type, x.Id)))
        {
            Entity cb = child.Clone();
            child.Deleted = true;
            child.TrashRoot = false;
            child.CascadeGroup = group;
            child.DeletedAt = c.Now;
            child.DeletedDevice = c.Actor.DeviceName;
            await c.Writer.UpdateAsync(c, cb, child, "delete");
        }
        await rules.AfterDeleteAsync(c, e);
        return e;
    }

    public async Task<Entity> RestoreAsync(OpContext c, string type, Guid id)
    {
        if (EntityTypes.ReadOnly.Contains(type))
            throw MutationException.Rejected(ErrorCodes.ReadOnlyEntity, $"Entity type {type} is managed by the server");
        Entity? e = await c.Tx.GetAsync(type, id);
        if (e is null || e.Purged || !e.Deleted)
            throw MutationException.Rejected(ErrorCodes.NotFound, $"{type} {id} is not in the trash");
        EntityRules rules = c.Rules.For(type);
        await rules.OnRestoreCheckAsync(c, e);
        List<Entity> targets = new() { e };
        if (e.TrashRoot && e.CascadeGroup is { } g)
            targets.AddRange((await c.Tx.ListByCascadeGroupAsync(g)).Where(x => !(x.Type == type && x.Id == id)));
        foreach (Entity t in targets)
        {
            Entity before = t.Clone();
            t.Deleted = false;
            t.TrashRoot = false;
            t.CascadeGroup = null;
            t.DeletedAt = null;
            t.DeletedDevice = null;
            await c.Writer.UpdateAsync(c, before, t, "restore");
        }
        await rules.AfterRestoreAsync(c, e);
        return e;
    }
}

/// <summary>Stock movements (Server API section 5.12).</summary>
public sealed class StockCommand
{
    public async Task<Entity> ExecuteAsync(OpContext c, JsonObject m)
    {
        Dictionary<string, string> errors = new();
        Guid? itemId = ReadGuid(m, "itemId", errors, required: true);
        string? kind = m.Str("kind");
        if (kind is null || !Enums.StockKinds.Contains(kind)) errors["kind"] = "invalid_value";
        Guid? from = ReadGuid(m, "fromLocationId", errors);
        Guid? to = ReadGuid(m, "toLocationId", errors);
        Guid? loc = ReadGuid(m, "locationId", errors);
        Guid? projectId = ReadGuid(m, "projectId", errors);
        string? reason = m.Str("reason");
        string? note = m.Str("note");
        if (note is { Length: > 100_000 }) errors["note"] = "too_long";
        if (!Dec.TryParse(m.Str("quantity"), out decimal qty)) errors["quantity"] = "invalid_decimal";
        else if (kind == "count" ? qty < 0 : qty <= 0) errors["quantity"] = kind == "count" ? "must_not_be_negative" : "must_be_positive";
        if (errors.Count > 0) throw MutationException.Validation("Validation failed for stock operation", errors);

        Entity item = await c.RequireLiveAsync(EntityTypes.Item, itemId!.Value);
        if (item.Data.Str("trackingMode") != "quantity")
            throw MutationException.Rejected(ErrorCodes.WrongTrackingMode, "Stock operations apply to quantity-tracked items only");
        Entity? uom = await c.Tx.GetAsync(EntityTypes.Uom, item.Data.GuidOf("uomId")!.Value);
        if (!Dec.IsInteger(qty) && uom?.Data.Bool("allowFraction") != true) errors["quantity"] = "fraction_not_allowed";

        string[]? allowedReasons = kind switch { "in" => Enums.InReasons, "out" => Enums.OutReasons, _ => null };
        if (allowedReasons is not null)
        {
            if (reason is null || !allowedReasons.Contains(reason)) errors["reason"] = "invalid_value";
        }
        else if (reason is not null) errors["reason"] = "not_allowed_for_kind";
        if (kind is "to_project" or "from_project" && projectId is null) errors["projectId"] = "required";
        if (kind is not ("to_project" or "from_project") && projectId is not null) errors["projectId"] = "not_allowed_for_kind";
        if (kind == "move" && from == to) errors["toLocationId"] = "must_differ_from_fromLocationId";
        if (errors.Count > 0) throw MutationException.Validation("Validation failed for stock operation", errors);

        foreach (Guid? l in new[] { from, to, loc }.Where(x => x is not null).Distinct())
            await c.RequireLiveAsync(EntityTypes.Location, l!.Value);
        if (projectId is not null) await c.RequireLiveAsync(EntityTypes.Project, projectId.Value);

        JsonObject fields = new()
        {
            ["itemId"] = Fmt.G(itemId.Value), ["kind"] = kind, ["quantity"] = Dec.Format(qty), ["reason"] = reason, ["note"] = note,
        };
        switch (kind)
        {
            case "in":
                await StockJournal.ChangeEntryAsync(c, itemId.Value, to, p => p + qty);
                fields["toLocationId"] = JsonX.FromGuid(to);
                break;
            case "out":
                await StockJournal.ChangeEntryAsync(c, itemId.Value, from, p => p - qty);
                fields["fromLocationId"] = JsonX.FromGuid(from);
                break;
            case "move":
                await StockJournal.ChangeEntryAsync(c, itemId.Value, from, p => p - qty);
                await StockJournal.ChangeEntryAsync(c, itemId.Value, to, p => p + qty);
                fields["fromLocationId"] = JsonX.FromGuid(from);
                fields["toLocationId"] = JsonX.FromGuid(to);
                break;
            case "count":
            {
                (decimal prev, _) = await StockJournal.ChangeEntryAsync(c, itemId.Value, loc, _ => qty);
                fields["locationId"] = JsonX.FromGuid(loc);
                fields["previousQuantity"] = Dec.Format(prev);
                break;
            }
            case "to_project":
                await StockJournal.ChangeEntryAsync(c, itemId.Value, from, p => p - qty);
                await StockJournal.AddAssignedAsync(c, projectId!.Value, itemId.Value, qty);
                fields["fromLocationId"] = JsonX.FromGuid(from);
                fields["projectId"] = JsonX.FromGuid(projectId);
                break;
            case "from_project":
                await StockJournal.ChangeEntryAsync(c, itemId.Value, to, p => p + qty);
                await StockJournal.AddAssignedAsync(c, projectId!.Value, itemId.Value, -qty);
                fields["toLocationId"] = JsonX.FromGuid(to);
                fields["projectId"] = JsonX.FromGuid(projectId);
                break;
        }
        Entity op = await StockJournal.RecordAsync(c, c.MutationId!.Value, fields);
        JsonObject summary = new()
        {
            ["field"] = "stock", ["old"] = null,
            ["new"] = new JsonObject { ["kind"] = kind, ["quantity"] = Dec.Format(qty), ["operationId"] = Fmt.G(op.Id) },
        };
        await c.Writer.WriteHistoryAsync(c, op, "stock", new JsonArray(summary), item.Id, EntityTypes.Item);
        return op;
    }

    private static Guid? ReadGuid(JsonObject m, string key, Dictionary<string, string> errors, bool required = false)
    {
        JsonNode? n = m[key];
        if (n.IsNull())
        {
            if (required) errors[key] = "required";
            return null;
        }
        if (n is JsonValue v && v.TryGetValue<string>(out string? s) && Guid.TryParse(s, out Guid g)) return g;
        errors[key] = "invalid_uuid";
        return null;
    }
}

/// <summary>purchase.receive (Server API section 6.9).</summary>
public sealed class PurchaseReceiveCommand
{
    private const int MaxInstances = 10_000;

    public async Task<Entity> ExecuteAsync(OpContext c, JsonObject m)
    {
        Dictionary<string, string> errors = new();
        Guid? lineId = m.GuidOf("lineId");
        if (lineId is null) errors["lineId"] = "required";
        if (!Dec.TryParse(m.Str("quantity"), out decimal qty) || qty <= 0) errors["quantity"] = "must_be_positive";
        Guid? locationId = null;
        if (!m["locationId"].IsNull())
        {
            locationId = m.GuidOf("locationId");
            if (locationId is null) errors["locationId"] = "invalid_uuid";
        }
        string receivedOn = Fmt.Date(c.OccurredAt);
        if (!m["receivedOn"].IsNull())
        {
            string? r = m.Str("receivedOn");
            if (Fmt.TryParseDate(r, out _)) receivedOn = r!;
            else errors["receivedOn"] = "invalid_date";
        }
        if (errors.Count > 0) throw MutationException.Validation("Validation failed for purchase.receive", errors);

        Entity? line = await c.Tx.GetAsync(EntityTypes.PurchaseLine, lineId!.Value);
        if (line is null || !line.Live) throw MutationException.Rejected(ErrorCodes.NotFound, $"Purchase line {lineId} was not found");
        Guid itemId = line.Data.GuidOf("itemId") ??
                      throw MutationException.Rejected(ErrorCodes.ItemRequired, "The purchase line must be linked to a catalog item first");
        if (line.Data.Str("status") != "ordered") throw MutationException.Validation("status", "line_must_be_ordered");
        decimal lineQty = line.Data.Dec("quantity")!.Value;
        if (qty > lineQty) throw MutationException.Validation("quantity", "exceeds_line_quantity");
        Entity item = await c.RequireLiveAsync(EntityTypes.Item, itemId);
        if (!await PurchaseLineRules.QuantityAllowedAsync(c, item, qty)) throw MutationException.Validation("quantity", "fraction_not_allowed");
        if (locationId is not null) await c.RequireLiveAsync(EntityTypes.Location, locationId.Value);

        Entity received;
        if (qty == lineQty)
        {
            await c.Writer.ModifyAsync(c, line, d =>
            {
                d["status"] = "received";
                d["receivedOn"] = receivedOn;
                d["destinationLocationId"] = JsonX.FromGuid(locationId);
            });
            received = line;
        }
        else
        {
            await c.Writer.ModifyAsync(c, line, d => d["quantity"] = Dec.Format(lineQty - qty));
            JsonObject data = (JsonObject)line.Data.DeepClone();
            data["quantity"] = Dec.Format(qty);
            data["status"] = "received";
            data["receivedOn"] = receivedOn;
            data["destinationLocationId"] = JsonX.FromGuid(locationId);
            received = await c.Writer.CreateAsync(c, EntityTypes.PurchaseLine, Ids.V5($"purchaseReceive:{c.MutationId}"), data);
        }

        if (item.Data.Str("trackingMode") == "quantity")
        {
            await StockJournal.ChangeEntryAsync(c, itemId, locationId, p => p + qty);
            await StockJournal.RecordAsync(c, Ids.V5($"purchaseReceiveOp:{c.MutationId}"), new JsonObject
            {
                ["itemId"] = Fmt.G(itemId), ["kind"] = "in", ["quantity"] = Dec.Format(qty), ["toLocationId"] = JsonX.FromGuid(locationId),
                ["reason"] = "purchase", ["purchaseLineId"] = Fmt.G(received.Id),
            });
        }
        else
        {
            if (qty > MaxInstances) throw MutationException.Validation("quantity", "too_many_instances");
            EntityRules rules = c.Rules.For(EntityTypes.Instance);
            for (int i = 0; i < (int)qty; i++)
            {
                JsonObject data = new();
                SchemaValidator.ApplyDefaults(rules.Schema, data);
                data["itemId"] = Fmt.G(itemId);
                data["locationId"] = JsonX.FromGuid(locationId);
                data["acquiredOn"] = receivedOn;
                data["price"] = line.Data.Obj("unitPrice")?.DeepClone();
                Entity inst = await c.Writer.CreateAsync(c, EntityTypes.Instance, Ids.V5($"purchaseReceive:{c.MutationId}:{i}"), data);
                await rules.AfterSaveAsync(c, null, inst);
            }
        }
        return line;
    }
}
