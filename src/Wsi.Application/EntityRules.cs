using System.Text.Json.Nodes;
using Wsi.Domain;
using static Wsi.Application.RuleHelpers;

namespace Wsi.Application;

public sealed class CategoryRules : EntityRules
{
    public override string Type => EntityTypes.Category;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        if (submitted.ContainsKey("parentId") || before is null)
        {
            Guid? parent = merged.GuidOf("parentId");
            if (parent is not null)
                await EnsureNoCycleAsync(c, Type, before?.Id ?? Guid.Empty, parent);
        }
        if (submitted.ContainsKey("defaultUomId")) await RequireRefAsync(c, EntityTypes.Uom, merged, "defaultUomId", errors);
    }

    public override async Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade)
    {
        string id = Fmt.G(e.Id);
        IReadOnlyList<Entity> kids = await c.Tx.ListAsync(Type, new EntityFilter("parentId", FilterOp.Eq, id));
        IReadOnlyList<Entity> items = await c.Tx.ListAsync(EntityTypes.Item, new EntityFilter("categoryId", FilterOp.Eq, id));
        if (kids.Count > 0 || items.Count > 0)
            throw MutationException.Conflict(ErrorCodes.NotEmpty, "Category has child categories or items",
                new JsonObject { ["reason"] = ErrorCodes.NotEmpty });
        cascade.AddRange(await c.Tx.ListAsync(EntityTypes.AttributeDef, new EntityFilter("categoryId", FilterOp.Eq, id)));
    }

    public override async Task OnRestoreCheckAsync(OpContext c, Entity e)
    {
        if (e.Data.GuidOf("parentId") is { } p) await c.RequireLiveAsync(Type, p);
    }
}

public sealed class AttributeDefRules : EntityRules
{
    public override string Type => EntityTypes.AttributeDef;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        await RequireRefAsync(c, EntityTypes.Category, merged, "categoryId", errors);
        string? dataType = merged.Str("dataType");
        Guid? dim = merged.GuidOf("dimensionId");
        bool isNumeric = dataType is "number" or "integer";
        if (dim is not null && !isNumeric) errors["dimensionId"] = "only_for_numeric_types";
        if (dim is not null && isNumeric) await RequireRefAsync(c, EntityTypes.Dimension, merged, "dimensionId", errors);
        Guid? unitId = merged.GuidOf("defaultUnitId");
        if (unitId is not null)
        {
            if (dim is null) errors["defaultUnitId"] = "requires_dimension";
            else
            {
                Entity? unit = await c.Tx.GetAsync(EntityTypes.MeasureUnit, unitId.Value);
                if (unit is null || !unit.Live) throw MutationException.RefNotFound(EntityTypes.MeasureUnit, unitId.Value);
                if (unit.Data.GuidOf("dimensionId") != dim) errors["defaultUnitId"] = "not_in_dimension";
            }
        }
        JsonArray options = merged["options"] as JsonArray ?? new JsonArray();
        bool isEnum = dataType is "enum" or "multi_enum";
        if (!isEnum && options.Count > 0) errors["options"] = "only_for_enum_types";
        if (before is null && isEnum && !submitted.ContainsKey("options")) errors["options"] = "required";

        if (before is not null && isEnum && submitted.ContainsKey("options"))
        {
            HashSet<Guid> oldIds = AttributeValues.OptionIds(before);
            HashSet<Guid> newIds = merged.Arr("options")!.Select(o => ((JsonObject)o!).GuidOf("id")!.Value).ToHashSet();
            List<Guid> removed = oldIds.Where(i => !newIds.Contains(i)).ToList();
            if (removed.Count > 0)
            {
                string key = Fmt.G(before.Id);
                IReadOnlyList<Entity> users = await c.Tx.ListAsync(EntityTypes.Item, new EntityFilter("attributes", FilterOp.HasKey, key), true);
                foreach (Entity item in users)
                {
                    JsonObject? value = item.Data.Obj("attributes")?.Obj(key);
                    if (removed.Any(r => AttributeValues.UsesOption(value, r)))
                        throw MutationException.Conflict(ErrorCodes.InUse, "Option is used by items",
                            new JsonObject { ["reason"] = ErrorCodes.InUse });
                }
            }
        }
    }
}

public sealed class UomRules : EntityRules
{
    public override string Type => EntityTypes.Uom;

    public override async Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade)
    {
        IReadOnlyList<Entity> users = await c.Tx.ListAsync(EntityTypes.Item, new EntityFilter("uomId", FilterOp.Eq, Fmt.G(e.Id)), true);
        if (users.Count > 0)
            throw MutationException.Conflict(ErrorCodes.InUse, "Unit of measure is used by items", new JsonObject { ["reason"] = ErrorCodes.InUse });
    }
}

public sealed class TagRules : EntityRules
{
    public override string Type => EntityTypes.Tag;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        if (!submitted.ContainsKey("name")) return;
        string name = NaturalComparer.Key(merged.Str("name")!);
        IReadOnlyList<Entity> tags = await c.Tx.ListAsync(Type);
        if (tags.Any(t => t.Id != before?.Id && NaturalComparer.Key(t.Data.Str("name") ?? "") == name))
            throw MutationException.Conflict(ErrorCodes.AlreadyExists, "A tag with this name already exists",
                new JsonObject { ["reason"] = ErrorCodes.AlreadyExists });
    }

    public override async Task AfterDeleteAsync(OpContext c, Entity e)
    {
        string id = Fmt.G(e.Id);
        foreach (string type in new[] { EntityTypes.Item, EntityTypes.Project })
        {
            IReadOnlyList<Entity> users = await c.Tx.ListAsync(type, new EntityFilter("tagIds", FilterOp.ArrayContains, id), true);
            foreach (Entity u in users)
                await c.Writer.ModifyAsync(c, u, d => d["tagIds"] = JsonX.ArrayOf(d.Guids("tagIds").Where(t => t != e.Id)));
        }
    }
}

public sealed class ItemRules : EntityRules
{
    public override string Type => EntityTypes.Item;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        string? mode = merged.Str("trackingMode");
        Guid? uomId = merged.GuidOf("uomId");
        Entity? uom = null;
        if (mode == "quantity")
        {
            if (uomId is null) errors["uomId"] = "required_for_quantity_items";
        }
        else if (uomId is not null) errors["uomId"] = "must_be_null_for_unit_items";
        if (uomId is not null && mode == "quantity")
        {
            uom = await c.Tx.GetAsync(EntityTypes.Uom, uomId.Value);
            if (uom is null || !uom.Live) throw MutationException.RefNotFound(EntityTypes.Uom, uomId.Value);
        }
        if (submitted.ContainsKey("categoryId")) await RequireRefAsync(c, EntityTypes.Category, merged, "categoryId", errors);
        if (submitted.ContainsKey("tagIds")) await RequireRefsAsync(c, EntityTypes.Tag, merged.Guids("tagIds"));
        if (submitted.ContainsKey("relatedItemIds"))
        {
            List<Guid> related = merged.Guids("relatedItemIds");
            if (before is not null && related.Contains(before.Id)) errors["relatedItemIds"] = "cannot_reference_itself";
            await RequireRefsAsync(c, EntityTypes.Item, related);
        }
        foreach (string f in new[] { "minStock", "reorderQuantity" })
        {
            RequireNotNegative(errors, merged, f);
            if (uom is not null && !uom.Data.Bool("allowFraction") && merged.Dec(f) is { } q && !Dec.IsInteger(q))
                errors[f] = "fraction_not_allowed";
        }
        if (submitted["attributes"] is JsonObject attrs) await ValidateAttributesAsync(c, merged, attrs, errors);
    }

    private static async Task ValidateAttributesAsync(OpContext c, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        List<Guid> keys = submitted.Where(kv => kv.Value is JsonObject).Select(kv => Guid.Parse(kv.Key)).ToList();
        if (keys.Count == 0) return;
        Dictionary<Guid, Entity> defs = (await c.Tx.GetManyAsync(EntityTypes.AttributeDef, keys)).ToDictionary(d => d.Id);
        List<Guid> unitIds = new();
        foreach (KeyValuePair<string, JsonNode?> kv in submitted)
            if (kv.Value is JsonObject v && v.GuidOf("unitId") is { } u) unitIds.Add(u);
        Dictionary<Guid, Entity> units = (await c.Tx.GetManyAsync(EntityTypes.MeasureUnit, unitIds)).ToDictionary(u => u.Id);
        JsonObject target = merged.Obj("attributes")!;
        foreach (KeyValuePair<string, JsonNode?> kv in submitted)
        {
            if (kv.Value is not JsonObject raw) continue;
            Guid defId = Guid.Parse(kv.Key);
            if (!defs.TryGetValue(defId, out Entity? def) || !def.Live) throw MutationException.RefNotFound(EntityTypes.AttributeDef, defId);
            (JsonObject? value, string? error) = AttributeValues.Normalize(def, raw, units);
            if (error is not null) errors[$"attributes.{kv.Key}"] = error;
            else target[kv.Key] = value;
        }
    }

    public override async Task PrepareCreateAsync(OpContext c, JsonObject data, Entity pending) =>
        pending.ShortCode = await NewShortCodeAsync(c, Type);

    public override async Task AfterSaveAsync(OpContext c, Entity? before, Entity after)
    {
        HashSet<Guid> oldSet = before?.Data.Guids("relatedItemIds").ToHashSet() ?? [];
        HashSet<Guid> newSet = after.Data.Guids("relatedItemIds").ToHashSet();
        foreach (Guid added in newSet.Except(oldSet)) await MirrorAsync(c, after.Id, added, true);
        foreach (Guid removed in oldSet.Except(newSet)) await MirrorAsync(c, after.Id, removed, false);
    }

    private static async Task MirrorAsync(OpContext c, Guid self, Guid other, bool add)
    {
        Entity? o = await c.Tx.GetAsync(EntityTypes.Item, other);
        if (o is null || !o.Live) return;
        List<Guid> list = o.Data.Guids("relatedItemIds");
        if (add == list.Contains(self)) return;
        if (add) list.Add(self); else list.Remove(self);
        await c.Writer.ModifyAsync(c, o, d => d["relatedItemIds"] = JsonX.ArrayOf(list));
    }

    public override async Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade)
    {
        string id = Fmt.G(e.Id);
        IReadOnlyList<Entity> instances = await c.Tx.ListAsync(EntityTypes.Instance, new EntityFilter("itemId", FilterOp.Eq, id));
        cascade.AddRange(instances);
        cascade.AddRange(await c.Tx.ListAsync(EntityTypes.StockEntry, new EntityFilter("itemId", FilterOp.Eq, id)));
        cascade.AddRange(await c.Tx.ListAsync(EntityTypes.ProjectLine, new EntityFilter("itemId", FilterOp.Eq, id)));
        IReadOnlyList<Entity> purchases = await c.Tx.ListAsync(EntityTypes.PurchaseLine, new EntityFilter("itemId", FilterOp.Eq, id));
        cascade.AddRange(purchases.Where(p => p.Data.Str("status") != "received"));
        cascade.AddRange(await c.Tx.ListAsync(EntityTypes.Attachment, new EntityFilter("ownerId", FilterOp.Eq, id)));
        foreach (Entity inst in instances)
            cascade.AddRange(await c.Tx.ListAsync(EntityTypes.Attachment, new EntityFilter("ownerId", FilterOp.Eq, Fmt.G(inst.Id))));
    }
}

public sealed class InstanceRules : EntityRules
{
    public override string Type => EntityTypes.Instance;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        Guid itemId = merged.GuidOf("itemId")!.Value;
        Entity item = await c.RequireLiveAsync(EntityTypes.Item, itemId);
        if (item.Data.Str("trackingMode") != "unit")
            throw MutationException.Rejected(ErrorCodes.WrongTrackingMode, "Instances exist only for unit-tracked items");
        if (merged.GuidOf("locationId") is not null && merged.GuidOf("projectId") is not null)
            errors["locationId"] = "location_and_project_are_exclusive";
        if (submitted.ContainsKey("locationId")) await RequireRefAsync(c, EntityTypes.Location, merged, "locationId", errors);
        if (submitted.ContainsKey("projectId")) await RequireRefAsync(c, EntityTypes.Project, merged, "projectId", errors);
    }

    public override async Task AfterSaveAsync(OpContext c, Entity? before, Entity after)
    {
        Guid itemId = after.Data.GuidOf("itemId")!.Value;
        Guid? loc = after.Data.GuidOf("locationId");
        Guid? proj = after.Data.GuidOf("projectId");
        bool active = after.Data.Str("status") == "active";
        if (before is null)
        {
            await StockJournal.RecordUnitOpAsync(c, "unit_in", after, null, loc, null);
            if (proj is not null)
            {
                await StockJournal.RecordUnitOpAsync(c, "unit_to_project", after, null, null, proj);
                await StockJournal.RecomputeUnitLineAsync(c, proj.Value, itemId, true);
            }
            return;
        }
        Guid? oldLoc = before.Data.GuidOf("locationId");
        Guid? oldProj = before.Data.GuidOf("projectId");
        bool wasActive = before.Data.Str("status") == "active";
        if (wasActive && !active)
            await StockJournal.RecordUnitOpAsync(c, "unit_out", after, oldLoc, null, oldProj);
        else if (!wasActive && active)
            await StockJournal.RecordUnitOpAsync(c, "unit_in", after, null, loc, null);
        else if (active)
        {
            if (oldProj != proj)
            {
                if (oldProj is not null) await StockJournal.RecordUnitOpAsync(c, "unit_from_project", after, null, loc, oldProj);
                if (proj is not null) await StockJournal.RecordUnitOpAsync(c, "unit_to_project", after, oldLoc, null, proj);
            }
            else if (oldLoc != loc)
                await StockJournal.RecordUnitOpAsync(c, "unit_move", after, oldLoc, loc, null);
        }
        if (oldProj is not null && (oldProj != proj || wasActive != active))
            await StockJournal.RecomputeUnitLineAsync(c, oldProj.Value, itemId, false);
        if (proj is not null && (oldProj != proj || wasActive != active))
            await StockJournal.RecomputeUnitLineAsync(c, proj.Value, itemId, active);
    }

    public override async Task AfterDeleteAsync(OpContext c, Entity e)
    {
        Guid itemId = e.Data.GuidOf("itemId")!.Value;
        Guid? proj = e.Data.GuidOf("projectId");
        if (e.Data.Str("status") == "active")
            await StockJournal.RecordUnitOpAsync(c, "unit_out", e, e.Data.GuidOf("locationId"), null, proj);
        if (proj is not null) await StockJournal.RecomputeUnitLineAsync(c, proj.Value, itemId, false);
    }

    public override async Task OnRestoreCheckAsync(OpContext c, Entity e) =>
        await c.RequireLiveAsync(EntityTypes.Item, e.Data.GuidOf("itemId")!.Value);

    public override async Task AfterRestoreAsync(OpContext c, Entity e)
    {
        Guid itemId = e.Data.GuidOf("itemId")!.Value;
        Guid? proj = e.Data.GuidOf("projectId");
        if (e.Data.Str("status") == "active")
            await StockJournal.RecordUnitOpAsync(c, "unit_in", e, null, e.Data.GuidOf("locationId"), null);
        if (proj is not null) await StockJournal.RecomputeUnitLineAsync(c, proj.Value, itemId, true);
    }
}

public sealed class LocationRules : EntityRules
{
    public override string Type => EntityTypes.Location;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        if (submitted.ContainsKey("parentId") || before is null)
        {
            Guid? parent = merged.GuidOf("parentId");
            if (parent is not null) await EnsureNoCycleAsync(c, Type, before?.Id ?? Guid.Empty, parent);
        }
    }

    public override async Task PrepareCreateAsync(OpContext c, JsonObject data, Entity pending) =>
        pending.ShortCode = await NewShortCodeAsync(c, Type);

    public override async Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade)
    {
        string id = Fmt.G(e.Id);
        IReadOnlyList<Entity> kids = await c.Tx.ListAsync(Type, new EntityFilter("parentId", FilterOp.Eq, id));
        IReadOnlyList<Entity> entries = await c.Tx.ListAsync(EntityTypes.StockEntry, new EntityFilter("locationId", FilterOp.Eq, id));
        IReadOnlyList<Entity> instances = await c.Tx.ListAsync(EntityTypes.Instance, new EntityFilter("locationId", FilterOp.Eq, id));
        if (kids.Count > 0 || entries.Any(x => x.Data.Dec("quantity") != 0) || instances.Any(i => i.Data.Str("status") == "active"))
            throw MutationException.Conflict(ErrorCodes.NotEmpty, "Location has child locations, stock or instances",
                new JsonObject { ["reason"] = ErrorCodes.NotEmpty });
        cascade.AddRange(await c.Tx.ListAsync(EntityTypes.Attachment, new EntityFilter("ownerId", FilterOp.Eq, id)));
    }

    public override async Task OnRestoreCheckAsync(OpContext c, Entity e)
    {
        if (e.Data.GuidOf("parentId") is { } p) await c.RequireLiveAsync(Type, p);
    }
}

public sealed class ProjectRules : EntityRules
{
    public override string Type => EntityTypes.Project;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        if (submitted.ContainsKey("tagIds")) await RequireRefsAsync(c, EntityTypes.Tag, merged.Guids("tagIds"));
        string? status = merged.Str("status");
        string? old = before?.Data.Str("status");
        string now = Fmt.Ts(c.Now);
        if (status is "active" or "done" && merged.Str("startedAt") is null) merged["startedAt"] = now;
        if (status == "done" && old != "done") merged["finishedAt"] = now;
        else if (status != "done" && old == "done") merged["finishedAt"] = null;
    }

    public override async Task PrepareCreateAsync(OpContext c, JsonObject data, Entity pending) =>
        pending.ShortCode = await NewShortCodeAsync(c, Type);

    public override async Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade)
    {
        string id = Fmt.G(e.Id);
        IReadOnlyList<Entity> lines = await c.Tx.ListAsync(EntityTypes.ProjectLine, new EntityFilter("projectId", FilterOp.Eq, id));
        IReadOnlyList<Entity> instances = await c.Tx.ListAsync(EntityTypes.Instance, new EntityFilter("projectId", FilterOp.Eq, id));
        if (lines.Any(l => (l.Data.Dec("assignedQuantity") ?? 0) != 0) || instances.Count > 0)
            throw MutationException.Conflict(ErrorCodes.NotEmpty, "Project still holds items", new JsonObject { ["reason"] = ErrorCodes.NotEmpty });
        cascade.AddRange(lines);
        cascade.AddRange(await c.Tx.ListAsync(EntityTypes.Attachment, new EntityFilter("ownerId", FilterOp.Eq, id)));
    }
}

public sealed class ProjectLineRules : EntityRules
{
    public override string Type => EntityTypes.ProjectLine;

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        RequireNotNegative(errors, merged, "plannedQuantity");
        if (before is not null) return;
        Guid projectId = merged.GuidOf("projectId")!.Value;
        Guid itemId = merged.GuidOf("itemId")!.Value;
        await c.RequireLiveAsync(EntityTypes.Project, projectId);
        await c.RequireLiveAsync(EntityTypes.Item, itemId);
        IReadOnlyList<Entity> lines = await c.Tx.ListAsync(Type, new EntityFilter("projectId", FilterOp.Eq, Fmt.G(projectId)));
        if (lines.Any(l => l.Data.GuidOf("itemId") == itemId))
            throw MutationException.Conflict(ErrorCodes.AlreadyExists, "The project already has a line for this item",
                new JsonObject { ["reason"] = ErrorCodes.AlreadyExists });
    }

    public override Task PrepareCreateAsync(OpContext c, JsonObject data, Entity pending)
    {
        data["assignedQuantity"] = "0";
        return Task.CompletedTask;
    }

    public override Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade)
    {
        if ((e.Data.Dec("assignedQuantity") ?? 0) != 0)
            throw MutationException.Conflict(ErrorCodes.NotEmpty, "Line has assigned quantity", new JsonObject { ["reason"] = ErrorCodes.NotEmpty });
        return Task.CompletedTask;
    }

    public override async Task OnRestoreCheckAsync(OpContext c, Entity e)
    {
        await c.RequireLiveAsync(EntityTypes.Project, e.Data.GuidOf("projectId")!.Value);
        await c.RequireLiveAsync(EntityTypes.Item, e.Data.GuidOf("itemId")!.Value);
    }
}

public sealed class PurchaseLineRules : EntityRules
{
    public override string Type => EntityTypes.PurchaseLine;

    private static readonly Dictionary<string, string[]> Transitions = new()
    {
        ["to_buy"] = ["ordered", "cancelled"],
        ["ordered"] = ["to_buy", "cancelled"],
        ["cancelled"] = ["to_buy"],
        ["received"] = [],
    };

    public override async Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        Guid? itemId = merged.GuidOf("itemId");
        string? title = merged.Str("title");
        if ((itemId is null) == string.IsNullOrWhiteSpace(title)) errors["itemId"] = "exactly_one_of_itemId_or_title";
        decimal? qty = merged.Dec("quantity");
        if (qty is null or <= 0) errors["quantity"] = "must_be_positive";
        string status = merged.Str("status")!;
        string? old = before?.Data.Str("status");
        if (before is null && status == "received") errors["status"] = "received_only_via_purchase_receive";
        if (before is not null && status != old)
        {
            if (!Transitions[old!].Contains(status)) errors["status"] = "transition_not_allowed";
            else if (status == "ordered" && !submitted.ContainsKey("orderedOn") && merged.Str("orderedOn") is null)
                merged["orderedOn"] = Fmt.Date(c.Now);
        }
        if (before is null && status == "ordered" && !submitted.ContainsKey("orderedOn")) merged["orderedOn"] = Fmt.Date(c.Now);
        if (old == "received")
            foreach (string f in submitted.Select(kv => kv.Key).Where(k => k != "note" && !JsonX.Same(before!.Data[k], merged[k])))
                throw MutationException.Rejected(ErrorCodes.ImmutableField, $"Field {f} of a received line cannot be changed",
                    new JsonObject { ["field"] = f });
        if (itemId is not null && (submitted.ContainsKey("itemId") || before is null))
        {
            Entity item = await c.RequireLiveAsync(EntityTypes.Item, itemId.Value);
            if (qty is { } q && !await QuantityAllowedAsync(c, item, q)) errors["quantity"] = "fraction_not_allowed";
        }
        if (submitted.ContainsKey("destinationLocationId")) await RequireRefAsync(c, EntityTypes.Location, merged, "destinationLocationId", errors);
        if (submitted.ContainsKey("projectId")) await RequireRefAsync(c, EntityTypes.Project, merged, "projectId", errors);
    }

    public static async Task<bool> QuantityAllowedAsync(OpContext c, Entity item, decimal q)
    {
        if (Dec.IsInteger(q)) return true;
        if (item.Data.Str("trackingMode") == "unit") return false;
        Entity? uom = item.Data.GuidOf("uomId") is { } id ? await c.Tx.GetAsync(EntityTypes.Uom, id) : null;
        return uom?.Data.Bool("allowFraction") == true;
    }
}

public sealed class AttachmentRules : EntityRules
{
    public override string Type => EntityTypes.Attachment;
    public override bool CreatableViaUpsert => false;

    public override async Task AfterSaveAsync(OpContext c, Entity? before, Entity after)
    {
        if (!after.Data.Bool("isMain") || before?.Data.Bool("isMain") == true) return;
        string owner = after.Data.Str("ownerId")!;
        IReadOnlyList<Entity> others = await c.Tx.ListAsync(Type, new EntityFilter("ownerId", FilterOp.Eq, owner));
        foreach (Entity o in others.Where(x => x.Id != after.Id && x.Data.Bool("isMain")))
            await c.Writer.ModifyAsync(c, o, d => d["isMain"] = false);
    }
}

public sealed class SavedViewRules : EntityRules
{
    public override string Type => EntityTypes.SavedView;

    public override Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted, Dictionary<string, string> errors)
    {
        if (submitted.ContainsKey("query"))
            foreach (KeyValuePair<string, string> kv in ItemQuery.Parse(merged.Obj("query")).Errors) errors[$"query.{kv.Key}"] = kv.Value;
        return Task.CompletedTask;
    }
}

public sealed class ReadOnlyRules(string type) : EntityRules
{
    public override string Type => type;
}
