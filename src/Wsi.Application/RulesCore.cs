using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Entity-specific validation, derived effects and delete/restore behaviour.</summary>
public abstract class EntityRules
{
    public abstract string Type { get; }
    public EntitySchema Schema => Schemas.Get(Type);
    public virtual bool CreatableViaUpsert => true;

    /// <summary>Validates the merged state; may normalise <paramref name="merged"/> (e.g. attribute base values).</summary>
    public virtual Task ValidateAsync(OpContext c, Entity? before, JsonObject merged, JsonObject submitted,
        Dictionary<string, string> errors) => Task.CompletedTask;

    /// <summary>Called for new entities before they are stored (server defaults, short codes).</summary>
    public virtual Task PrepareCreateAsync(OpContext c, JsonObject data, Entity pending) => Task.CompletedTask;

    public virtual Task AfterSaveAsync(OpContext c, Entity? before, Entity after) => Task.CompletedTask;

    /// <summary>Checks that the entity can be deleted and collects the cascade.</summary>
    public virtual Task OnDeleteAsync(OpContext c, Entity e, List<Entity> cascade) => Task.CompletedTask;

    public virtual Task AfterDeleteAsync(OpContext c, Entity e) => Task.CompletedTask;
    public virtual Task OnRestoreCheckAsync(OpContext c, Entity e) => Task.CompletedTask;
    public virtual Task AfterRestoreAsync(OpContext c, Entity e) => Task.CompletedTask;
}

public sealed class RulesRegistry
{
    private readonly Dictionary<string, EntityRules> _rules;
    public RulesRegistry(IEnumerable<EntityRules> rules) => _rules = rules.ToDictionary(r => r.Type);
    public EntityRules For(string type) => _rules[type];
}

/// <summary>Shared lookups and checks used by several rule classes.</summary>
public static class RuleHelpers
{
    public static async Task RequireRefAsync(OpContext c, string type, JsonObject data, string field, Dictionary<string, string> errors)
    {
        Guid? id = data.GuidOf(field);
        if (id is null) return;
        Entity? e = await c.Tx.GetAsync(type, id.Value);
        if (e is null || !e.Live) throw MutationException.RefNotFound(type, id.Value);
    }

    public static async Task RequireRefsAsync(OpContext c, string type, IEnumerable<Guid> ids)
    {
        List<Guid> list = ids.Distinct().ToList();
        if (list.Count == 0) return;
        IReadOnlyList<Entity> found = await c.Tx.GetManyAsync(type, list);
        foreach (Guid id in list)
        {
            Entity? e = found.FirstOrDefault(x => x.Id == id);
            if (e is null || !e.Live) throw MutationException.RefNotFound(type, id);
        }
    }

    /// <summary>Throws a validation error when setting <paramref name="parentId"/> as parent of <paramref name="selfId"/> would create a cycle.</summary>
    public static async Task EnsureNoCycleAsync(OpContext c, string type, Guid selfId, Guid? parentId)
    {
        Guid? cur = parentId;
        int guard = 0;
        while (cur is not null)
        {
            if (cur == selfId) throw MutationException.Validation("parentId", "cycle");
            Entity? p = await c.Tx.GetAsync(type, cur.Value);
            if (p is null || !p.Live) throw MutationException.RefNotFound(type, cur.Value);
            cur = p.Data.GuidOf("parentId");
            if (++guard > 100_000) throw MutationException.Validation("parentId", "tree_too_deep");
        }
    }

    public static async Task<string> NewShortCodeAsync(OpContext c, string type)
    {
        for (int i = 0; i < 50; i++)
        {
            string code = ShortCodes.Generate();
            if (await c.Tx.FindByShortCodeAsync(type, code) is null) return code;
        }
        throw new InvalidOperationException("Could not generate a unique short code");
    }

    public static void RequireNotNegative(Dictionary<string, string> errors, JsonObject data, string field)
    {
        decimal? d = data.Dec(field);
        if (d is < 0) errors[field] = "must_not_be_negative";
    }
}
