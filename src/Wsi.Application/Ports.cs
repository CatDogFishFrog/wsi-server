using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Who performs a command (architecture 5.2). Origin is an open string.</summary>
public sealed record ActorContext(string? ClientId, string DeviceName, string Origin)
{
    public static ActorContext System(string device = "system") => new(null, device, "system");
}

public enum FilterOp { Eq, ArrayContains, HasKey }

/// <summary>Simple filter over a JSON field of entity data.</summary>
public sealed record EntityFilter(string Field, FilterOp Op, string Value);

public sealed class HistoryEntry
{
    public long Id { get; set; }
    public long Rev { get; set; }
    public required string EntityType { get; init; }
    public required Guid EntityId { get; init; }
    public DateTime At { get; set; }
    public DateTime OccurredAt { get; set; }
    public string? ClientId { get; set; }
    public string? DeviceName { get; set; }
    public required string Origin { get; init; }
    public required string Action { get; init; }
    public JsonArray Changes { get; set; } = new();
}

public sealed record ChangedRef(string Type, Guid Id, long Rev, bool Deleted);

public sealed record StoredMutation(Guid Id, JsonObject Result);

public interface IReadTx
{
    Task<Entity?> GetAsync(string type, Guid id);
    Task<IReadOnlyList<Entity>> GetManyAsync(string type, IReadOnlyCollection<Guid> ids);
    Task<IReadOnlyList<Entity>> ListAsync(string type, EntityFilter? filter = null, bool includeDeleted = false);
    Task<IReadOnlyList<Entity>> ListByCascadeGroupAsync(Guid group);
    Task<long> LatestRevAsync();
    Task<IReadOnlyList<HistoryEntry>> HistoryAfterAsync(string type, Guid id, long afterRev);
    Task<Entity?> FindByShortCodeAsync(string type, string code);
    Task<StoredMutation?> GetMutationAsync(Guid id);
    Task<string?> GetMetaAsync(string key);
    /// <summary>Entities (any state) with rev &gt; since ordered by rev.</summary>
    Task<IReadOnlyList<Entity>> ChangesAfterAsync(long since, int take);
    /// <summary>History of one entity, newest first; <paramref name="beforeId"/> is an exclusive upper bound of the history id.</summary>
    Task<IReadOnlyList<HistoryEntry>> HistoryPageAsync(string type, Guid id, int take, long? beforeId);
    /// <summary>Deleted trash roots (not purged), newest first.</summary>
    Task<IReadOnlyList<Entity>> TrashPageAsync(string? type, int take, TrashCursor? after);
    /// <summary>Trash roots deleted before the cutoff, oldest first.</summary>
    Task<IReadOnlyList<Entity>> TrashOlderThanAsync(DateTime cutoff, int take);
}

public sealed record TrashCursor(DateTime DeletedAt, string Type, Guid Id);

public interface ITx : IReadTx
{
    DateTime Now { get; }
    List<ChangedRef> Changed { get; }
    Task<long> NextRevAsync();
    Task SaveAsync(Entity entity, bool isNew);
    Task AddHistoryAsync(HistoryEntry entry);
    void Emit(string eventType, JsonObject payload);
    Task SaveMutationAsync(Guid id, JsonObject result);
    Task SetMetaAsync(string key, string value);
}

/// <summary>Write transactions take the global advisory lock (S-1) and roll back when the work throws.</summary>
public interface IStore
{
    Task<T> WriteAsync<T>(Func<ITx, Task<T>> work, CancellationToken ct = default);
    Task<T> ReadAsync<T>(Func<IReadTx, Task<T>> work, CancellationToken ct = default);
}

public sealed record OutboxEvent(long Id, string Type, JsonObject Payload);

public interface IEventSubscriber
{
    bool Handles(string eventType);
    Task HandleAsync(OutboxEvent ev, CancellationToken ct);
}

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>Business-level failure of one mutation; the push adapter converts it into a result item.</summary>
public sealed class MutationException : Exception
{
    public string Status { get; }
    public string Code { get; }
    public JsonObject? Details { get; }
    public JsonArray? ConflictingFields { get; init; }
    public JsonObject? Current { get; init; }

    public MutationException(string status, string code, string message, JsonObject? details = null) : base(message)
    {
        Status = status;
        Code = code;
        Details = details;
    }

    public static MutationException Rejected(string code, string message, JsonObject? details = null) => new("rejected", code, message, details);
    public static MutationException Conflict(string code, string message, JsonObject? details = null) => new("conflict", code, message, details);

    public static MutationException Validation(string message, Dictionary<string, string> fieldErrors)
    {
        JsonObject fe = new();
        foreach (KeyValuePair<string, string> kv in fieldErrors) fe[kv.Key] = kv.Value;
        return Rejected(ErrorCodes.ValidationFailed, message, new JsonObject { ["fieldErrors"] = fe });
    }

    public static MutationException Validation(string field, string error) =>
        Validation($"Validation failed: {field}: {error}", new Dictionary<string, string> { [field] = error });

    public static MutationException RefNotFound(string what, Guid id) =>
        Rejected(ErrorCodes.ReferenceNotFound, $"{what} {id} does not exist or is deleted",
            new JsonObject { ["entityType"] = what, ["id"] = Fmt.G(id) });
}

/// <summary>Per-operation context passed to rules and commands.</summary>
public sealed class OpContext
{
    public required ITx Tx { get; init; }
    public required ActorContext Actor { get; init; }
    public required DateTime OccurredAt { get; init; }
    public Guid? MutationId { get; init; }
    public required EntityWriter Writer { get; init; }
    public required RulesRegistry Rules { get; init; }
    public DateTime Now => Tx.Now;

    public async Task<Entity> RequireLiveAsync(string type, Guid id)
    {
        Entity? e = await Tx.GetAsync(type, id);
        if (e is null || !e.Live) throw MutationException.RefNotFound(type, id);
        return e;
    }
}
