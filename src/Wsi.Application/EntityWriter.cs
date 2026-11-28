using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Single place where entity rows are created/changed: assigns revisions, writes history and tracks changes.</summary>
public sealed class EntityWriter
{
    private static readonly HashSet<string> NoHistory = [EntityTypes.StockEntry, EntityTypes.StockOperation];

    public async Task<Entity> CreateAsync(OpContext ctx, string type, Guid id, JsonObject data, string? shortCode = null)
    {
        Entity e = new()
        {
            Type = type, Id = id, Data = data, CreatedAt = ctx.Now, UpdatedAt = ctx.Now, ShortCode = shortCode,
        };
        e.Rev = await ctx.Tx.NextRevAsync();
        await ctx.Tx.SaveAsync(e, true);
        ctx.Tx.Changed.Add(new ChangedRef(type, id, e.Rev, false));
        if (type == EntityTypes.Attachment)
            ctx.Tx.Emit("AttachmentCreated", new JsonObject { ["id"] = Fmt.G(id) });
        await WriteHistoryAsync(ctx, e, "create", Diff(null, data));
        return e;
    }

    /// <summary>Persists the modified <paramref name="after"/>; <paramref name="before"/> is a clone taken before modification.</summary>
    public async Task UpdateAsync(OpContext ctx, Entity before, Entity after, string action = "update")
    {
        after.Rev = await ctx.Tx.NextRevAsync();
        after.UpdatedAt = ctx.Now;
        await ctx.Tx.SaveAsync(after, false);
        ctx.Tx.Changed.Add(new ChangedRef(after.Type, after.Id, after.Rev, after.Deleted));
        JsonArray changes = action is "delete" or "restore" ? new JsonArray() : Diff(before.Data, after.Data);
        await WriteHistoryAsync(ctx, after, action, changes);
    }

    /// <summary>Convenience for modifying data in place: clones, applies the mutation callback and saves.</summary>
    public async Task<Entity> ModifyAsync(OpContext ctx, Entity entity, Action<JsonObject> modify, string action = "update")
    {
        Entity before = entity.Clone();
        modify(entity.Data);
        if (JsonNode.DeepEquals(before.Data, entity.Data)) return entity;
        await UpdateAsync(ctx, before, entity, action);
        return entity;
    }

    public Task WriteHistoryAsync(OpContext ctx, Entity e, string action, JsonArray changes, Guid? entityIdOverride = null,
        string? entityTypeOverride = null)
    {
        string type = entityTypeOverride ?? e.Type;
        if (NoHistory.Contains(type) && action != "stock") return Task.CompletedTask;
        return ctx.Tx.AddHistoryAsync(new HistoryEntry
        {
            Rev = e.Rev, EntityType = type, EntityId = entityIdOverride ?? e.Id, At = ctx.Now, OccurredAt = ctx.OccurredAt,
            ClientId = ctx.Actor.ClientId, DeviceName = ctx.Actor.DeviceName, Origin = ctx.Actor.Origin, Action = action,
            Changes = changes,
        });
    }

    /// <summary>Field level diff; <c>attributes</c> are expanded per key (<c>attributes.&lt;defId&gt;</c>).</summary>
    public static JsonArray Diff(JsonObject? before, JsonObject after)
    {
        JsonArray res = new();
        List<string> keys = new(after.Select(kv => kv.Key));
        if (before != null) keys.AddRange(before.Select(kv => kv.Key).Where(k => !keys.Contains(k)));
        foreach (string k in keys)
        {
            JsonNode? o = before?[k];
            JsonNode? n = after[k];
            if (k == "attributes")
            {
                JsonObject? ob = o as JsonObject;
                JsonObject? nb = n as JsonObject;
                HashSet<string> ak = new();
                if (ob != null) foreach (KeyValuePair<string, JsonNode?> kv in ob) ak.Add(kv.Key);
                if (nb != null) foreach (KeyValuePair<string, JsonNode?> kv in nb) ak.Add(kv.Key);
                foreach (string a in ak)
                {
                    JsonNode? ov = ob?[a];
                    JsonNode? nv = nb?[a];
                    if (!JsonNode.DeepEquals(ov, nv)) res.Add(Change($"attributes.{a}", ov, nv));
                }
                continue;
            }
            if (!JsonNode.DeepEquals(o, n)) res.Add(Change(k, o, n));
        }
        return res;
    }

    private static JsonObject Change(string field, JsonNode? o, JsonNode? n) => new()
    {
        ["field"] = field, ["old"] = o?.DeepClone(), ["new"] = n?.DeepClone(),
    };
}
