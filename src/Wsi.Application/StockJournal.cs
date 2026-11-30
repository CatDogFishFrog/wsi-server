using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Maintains stockEntry, stockOperation and projectLine state (Server API sections 5.10-5.13, S-6).</summary>
public static class StockJournal
{
    public static async Task<Entity> RecordAsync(OpContext c, Guid id, JsonObject fields)
    {
        JsonObject data = new();
        SchemaValidator.ApplyDefaults(Schemas.Get(EntityTypes.StockOperation), data);
        foreach (KeyValuePair<string, JsonNode?> kv in fields) data[kv.Key] = kv.Value?.DeepClone();
        data["occurredAt"] = Fmt.Ts(c.OccurredAt);
        data["recordedAt"] = Fmt.Ts(c.Now);
        data["deviceName"] = c.Actor.DeviceName;
        data["origin"] = c.Actor.Origin;
        return await c.Writer.CreateAsync(c, EntityTypes.StockOperation, id, data);
    }

    /// <summary>Applies <paramref name="f"/> to the quantity at a place; zero quantities are tombstoned.</summary>
    public static async Task<(decimal previous, decimal current)> ChangeEntryAsync(OpContext c, Guid itemId, Guid? locationId,
        Func<decimal, decimal> f)
    {
        Guid id = Ids.StockEntry(itemId, locationId);
        Entity? e = await c.Tx.GetAsync(EntityTypes.StockEntry, id);
        decimal prev = e is { Live: true } ? e.Data.Dec("quantity") ?? 0m : 0m;
        decimal now = f(prev);
        if (now == 0)
        {
            if (e is { Live: true })
            {
                Entity before = e.Clone();
                e.Deleted = true;
                e.DeletedAt = c.Now;
                e.TrashRoot = false;
                e.CascadeGroup = null;
                await c.Writer.UpdateAsync(c, before, e, "delete");
            }
        }
        else if (e is null)
        {
            JsonObject data = new()
            {
                ["itemId"] = Fmt.G(itemId), ["locationId"] = JsonX.FromGuid(locationId), ["quantity"] = Dec.Format(now),
            };
            await c.Writer.CreateAsync(c, EntityTypes.StockEntry, id, data);
        }
        else
        {
            Entity before = e.Clone();
            if (e.Deleted)
            {
                e.Deleted = false;
                e.DeletedAt = null;
                e.DeletedDevice = null;
                e.CascadeGroup = null;
                e.TrashRoot = false;
            }
            e.Data["quantity"] = Dec.Format(now);
            await c.Writer.UpdateAsync(c, before, e, "update");
        }
        return (prev, now);
    }

    /// <summary>Finds (or creates/revives) the project line for the pair; used when an item first enters a project.</summary>
    public static async Task<Entity> EnsureLineAsync(OpContext c, Guid projectId, Guid itemId)
    {
        IReadOnlyList<Entity> lines = await c.Tx.ListAsync(EntityTypes.ProjectLine, new EntityFilter("projectId", FilterOp.Eq, Fmt.G(projectId)), true);
        Entity? line = lines.FirstOrDefault(l => l.Data.GuidOf("itemId") == itemId && l.Live)
                       ?? lines.FirstOrDefault(l => l.Data.GuidOf("itemId") == itemId);
        if (line is null)
        {
            JsonObject data = new()
            {
                ["projectId"] = Fmt.G(projectId), ["itemId"] = Fmt.G(itemId), ["plannedQuantity"] = null,
                ["assignedQuantity"] = "0", ["note"] = null,
            };
            return await c.Writer.CreateAsync(c, EntityTypes.ProjectLine, Ids.ProjectLine(projectId, itemId), data);
        }
        if (line.Deleted)
        {
            Entity before = line.Clone();
            line.Deleted = false;
            line.DeletedAt = null;
            line.DeletedDevice = null;
            line.CascadeGroup = null;
            line.TrashRoot = false;
            line.Data["plannedQuantity"] = null;
            line.Data["note"] = null;
            line.Data["assignedQuantity"] = "0";
            await c.Writer.UpdateAsync(c, before, line, "restore");
        }
        return line;
    }

    public static async Task SetAssignedAsync(OpContext c, Entity line, decimal value)
    {
        string text = Dec.Format(value);
        if (line.Data.Str("assignedQuantity") == text) return;
        await c.Writer.ModifyAsync(c, line, d => d["assignedQuantity"] = text);
    }

    public static async Task AddAssignedAsync(OpContext c, Guid projectId, Guid itemId, decimal delta)
    {
        Entity line = await EnsureLineAsync(c, projectId, itemId);
        await SetAssignedAsync(c, line, (line.Data.Dec("assignedQuantity") ?? 0m) + delta);
    }

    /// <summary>For unit items assignedQuantity is the number of active instances in the project.</summary>
    public static async Task RecomputeUnitLineAsync(OpContext c, Guid projectId, Guid itemId, bool createIfMissing)
    {
        IReadOnlyList<Entity> instances = await c.Tx.ListAsync(EntityTypes.Instance, new EntityFilter("itemId", FilterOp.Eq, Fmt.G(itemId)));
        int count = instances.Count(i => i.Data.GuidOf("projectId") == projectId && i.Data.Str("status") == "active");
        Entity? line;
        if (createIfMissing) line = await EnsureLineAsync(c, projectId, itemId);
        else
        {
            IReadOnlyList<Entity> lines = await c.Tx.ListAsync(EntityTypes.ProjectLine, new EntityFilter("projectId", FilterOp.Eq, Fmt.G(projectId)));
            line = lines.FirstOrDefault(l => l.Data.GuidOf("itemId") == itemId);
        }
        if (line is not null) await SetAssignedAsync(c, line, count);
    }

    public static async Task RecordUnitOpAsync(OpContext c, string kind, Entity instance, Guid? from, Guid? to, Guid? projectId)
    {
        JsonObject f = new()
        {
            ["itemId"] = instance.Data.Str("itemId"), ["kind"] = kind, ["quantity"] = "1",
            ["fromLocationId"] = JsonX.FromGuid(from), ["toLocationId"] = JsonX.FromGuid(to),
            ["projectId"] = JsonX.FromGuid(projectId), ["instanceId"] = Fmt.G(instance.Id),
        };
        await RecordAsync(c, Ids.New(), f);
    }
}
