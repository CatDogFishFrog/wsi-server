using System.Data;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Wsi.Application;
using Wsi.Domain;

namespace Wsi.Infrastructure;

/// <summary>Invoked after a write transaction has been committed (outbox dispatch).</summary>
public interface IPostCommitHook
{
    Task AfterCommitAsync(CancellationToken ct);
}

public sealed class PgStore(NpgsqlDataSource dataSource, IServiceProvider services) : IStore
{
    /// <summary>Key of the global write lock (S-1); held for the duration of every write transaction.</summary>
    public const long WriteLockKey = 0x5753_4900_0001;

    public async Task<T> WriteAsync<T>(Func<ITx, Task<T>> work, CancellationToken ct = default)
    {
        T result;
        PgWriteTx wtx;
        await using (NpgsqlConnection conn = await dataSource.OpenConnectionAsync(ct))
        {
            await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct);
            await using (NpgsqlCommand lockCmd = new("SELECT pg_advisory_xact_lock($1)", conn, tx))
            {
                lockCmd.Parameters.Add(new NpgsqlParameter { Value = WriteLockKey });
                await lockCmd.ExecuteNonQueryAsync(ct);
            }
            wtx = new PgWriteTx(conn, tx, ct);
            result = await work(wtx);
            await wtx.FlushEventsAsync();
            await tx.CommitAsync(ct);
        }
        if (wtx.Changed.Count > 0 || wtx.HasEvents)
            foreach (IPostCommitHook h in services.GetServices<IPostCommitHook>()) await h.AfterCommitAsync(ct);
        return result;
    }

    public async Task<T> ReadAsync<T>(Func<IReadTx, Task<T>> work, CancellationToken ct = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(ct);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await using (NpgsqlCommand ro = new("SET TRANSACTION READ ONLY", conn, tx)) await ro.ExecuteNonQueryAsync(ct);
        T r = await work(new PgReadTx(conn, tx, ct));
        await tx.CommitAsync(ct);
        return r;
    }
}

public class PgReadTx(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct) : IReadTx
{
    private static readonly Regex Field = new("^[A-Za-z][A-Za-z0-9]*$", RegexOptions.Compiled);

    protected NpgsqlConnection Conn => conn;
    protected NpgsqlTransaction Tx => tx;
    protected CancellationToken Ct => ct;

    private const string Cols = "entity_type, id, rev, deleted, purged, trash_root, cascade_group, deleted_at, deleted_device, created_at, updated_at, short_code, data::text";

    protected NpgsqlCommand Cmd(string sql, params object?[] args)
    {
        NpgsqlCommand c = new(sql, conn, tx);
        foreach (object? a in args)
            c.Parameters.Add(a switch
            {
                JsonNode n => new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = n.ToJsonString() },
                null => new NpgsqlParameter { Value = DBNull.Value },
                _ => new NpgsqlParameter { Value = a },
            });
        return c;
    }

    protected static Entity Map(NpgsqlDataReader r) => new()
    {
        Type = r.GetString(0), Id = r.GetGuid(1), Rev = r.GetInt64(2), Deleted = r.GetBoolean(3), Purged = r.GetBoolean(4),
        TrashRoot = r.GetBoolean(5), CascadeGroup = r.IsDBNull(6) ? null : r.GetGuid(6),
        DeletedAt = r.IsDBNull(7) ? null : DateTime.SpecifyKind(r.GetDateTime(7), DateTimeKind.Utc), DeletedDevice = r.IsDBNull(8) ? null : r.GetString(8),
        CreatedAt = DateTime.SpecifyKind(r.GetDateTime(9), DateTimeKind.Utc), UpdatedAt = DateTime.SpecifyKind(r.GetDateTime(10), DateTimeKind.Utc),
        ShortCode = r.IsDBNull(11) ? null : r.GetString(11), Data = (JsonObject)JsonNode.Parse(r.GetString(12))!,
    };

    protected async Task<List<Entity>> QueryAsync(NpgsqlCommand cmd)
    {
        await using (cmd)
        {
            List<Entity> list = new();
            await using NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(Map(r));
            return list;
        }
    }

    public async Task<Entity?> GetAsync(string type, Guid id) =>
        (await QueryAsync(Cmd($"SELECT {Cols} FROM entities WHERE entity_type = $1 AND id = $2", type, id))).FirstOrDefault();

    public async Task<IReadOnlyList<Entity>> GetManyAsync(string type, IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0) return [];
        return await QueryAsync(Cmd($"SELECT {Cols} FROM entities WHERE entity_type = $1 AND id = ANY($2)", type, ids.ToArray()));
    }

    public async Task<IReadOnlyList<Entity>> ListAsync(string type, EntityFilter? filter = null, bool includeDeleted = false)
    {
        string sql = $"SELECT {Cols} FROM entities WHERE entity_type = $1 AND NOT purged" + (includeDeleted ? "" : " AND NOT deleted");
        List<object?> args = new() { type };
        if (filter is not null)
        {
            if (!Field.IsMatch(filter.Field)) throw new ArgumentException("Invalid filter field", nameof(filter));
            sql += filter.Op switch
            {
                FilterOp.Eq => $" AND data->>'{filter.Field}' = $2",
                FilterOp.ArrayContains => $" AND data->'{filter.Field}' @> to_jsonb($2::text)",
                FilterOp.HasKey => $" AND jsonb_exists(data->'{filter.Field}', $2)",
                _ => throw new ArgumentOutOfRangeException(),
            };
            args.Add(filter.Value);
        }
        return await QueryAsync(Cmd(sql + " ORDER BY rev", args.ToArray()));
    }

    public async Task<IReadOnlyList<Entity>> ListByCascadeGroupAsync(Guid group) =>
        await QueryAsync(Cmd($"SELECT {Cols} FROM entities WHERE cascade_group = $1 AND deleted AND NOT purged ORDER BY rev", group));

    public async Task<long> LatestRevAsync()
    {
        await using NpgsqlCommand c = Cmd("SELECT COALESCE(MAX(rev), 0) FROM entities");
        return (long)(await c.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<HistoryEntry>> HistoryAfterAsync(string type, Guid id, long afterRev) =>
        await HistoryAsync(Cmd("SELECT id, rev, entity_type, entity_id, at, occurred_at, client_id, device_name, origin, action, changes::text FROM history WHERE entity_type = $1 AND entity_id = $2 AND rev > $3 ORDER BY id", type, id, afterRev));

    public async Task<IReadOnlyList<HistoryEntry>> HistoryPageAsync(string type, Guid id, int take, long? beforeId)
    {
        const string cols = "SELECT id, rev, entity_type, entity_id, at, occurred_at, client_id, device_name, origin, action, changes::text FROM history WHERE entity_type = $1 AND entity_id = $2";
        return beforeId is null
            ? await HistoryAsync(Cmd(cols + " ORDER BY id DESC LIMIT $3", type, id, take))
            : await HistoryAsync(Cmd(cols + " AND id < $3 ORDER BY id DESC LIMIT $4", type, id, beforeId.Value, take));
    }

    private async Task<IReadOnlyList<HistoryEntry>> HistoryAsync(NpgsqlCommand cmd)
    {
        await using (cmd)
        {
            List<HistoryEntry> list = new();
            await using NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                list.Add(new HistoryEntry
                {
                    Id = r.GetInt64(0), Rev = r.GetInt64(1), EntityType = r.GetString(2), EntityId = r.GetGuid(3),
                    At = DateTime.SpecifyKind(r.GetDateTime(4), DateTimeKind.Utc), OccurredAt = DateTime.SpecifyKind(r.GetDateTime(5), DateTimeKind.Utc),
                    ClientId = r.IsDBNull(6) ? null : r.GetString(6), DeviceName = r.IsDBNull(7) ? null : r.GetString(7),
                    Origin = r.GetString(8), Action = r.GetString(9), Changes = (JsonArray)JsonNode.Parse(r.GetString(10))!,
                });
            return list;
        }
    }

    public async Task<Entity?> FindByShortCodeAsync(string type, string code) =>
        (await QueryAsync(Cmd($"SELECT {Cols} FROM entities WHERE entity_type = $1 AND short_code = $2", type, code))).FirstOrDefault();

    public async Task<StoredMutation?> GetMutationAsync(Guid id)
    {
        await using NpgsqlCommand c = Cmd("SELECT result::text FROM mutations WHERE id = $1", id);
        string? s = (string?)await c.ExecuteScalarAsync(ct);
        return s is null ? null : new StoredMutation(id, (JsonObject)JsonNode.Parse(s)!);
    }

    public async Task<string?> GetMetaAsync(string key)
    {
        await using NpgsqlCommand c = Cmd("SELECT value FROM meta WHERE key = $1", key);
        return (string?)await c.ExecuteScalarAsync(ct);
    }

    public async Task<IReadOnlyList<Entity>> ChangesAfterAsync(long since, int take) =>
        await QueryAsync(Cmd($"SELECT {Cols} FROM entities WHERE rev > $1 ORDER BY rev LIMIT $2", since, take));

    public async Task<IReadOnlyList<Entity>> TrashPageAsync(string? type, int take, TrashCursor? after)
    {
        string sql = $"SELECT {Cols} FROM entities WHERE deleted AND trash_root AND NOT purged";
        List<object?> args = new();
        if (type is not null) { args.Add(type); sql += $" AND entity_type = ${args.Count}"; }
        if (after is not null)
        {
            args.Add(after.DeletedAt); args.Add(after.Type); args.Add(after.Id);
            sql += $" AND (deleted_at, entity_type, id) < (${args.Count - 2}, ${args.Count - 1}, ${args.Count})";
        }
        args.Add(take);
        sql += $" ORDER BY deleted_at DESC, entity_type DESC, id DESC LIMIT ${args.Count}";
        return await QueryAsync(Cmd(sql, args.ToArray()));
    }

    public async Task<IReadOnlyList<Entity>> TrashOlderThanAsync(DateTime cutoff, int take) =>
        await QueryAsync(Cmd($"SELECT {Cols} FROM entities WHERE deleted AND trash_root AND NOT purged AND deleted_at < $1 ORDER BY deleted_at LIMIT $2", cutoff, take));
}

public sealed class PgWriteTx : PgReadTx, ITx
{
    private readonly List<(string Type, JsonObject Payload)> _events = [];

    public PgWriteTx(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct) : base(conn, tx, ct)
    {
        DateTime n = DateTime.UtcNow;
        Now = new DateTime(n.Ticks - n.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    public DateTime Now { get; }
    public List<ChangedRef> Changed { get; } = [];
    public bool HasEvents => _events.Count > 0;

    public async Task<long> NextRevAsync()
    {
        await using NpgsqlCommand c = Cmd("SELECT nextval('rev_seq')");
        return (long)(await c.ExecuteScalarAsync(Ct))!;
    }

    public async Task SaveAsync(Entity e, bool isNew)
    {
        string sql = isNew
            ? "INSERT INTO entities (entity_type, id, rev, deleted, purged, trash_root, cascade_group, deleted_at, deleted_device, created_at, updated_at, short_code, data) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13)"
            : "UPDATE entities SET rev=$3, deleted=$4, purged=$5, trash_root=$6, cascade_group=$7, deleted_at=$8, deleted_device=$9, created_at=$10, updated_at=$11, short_code=$12, data=$13 WHERE entity_type=$1 AND id=$2";
        await using NpgsqlCommand c = Cmd(sql, e.Type, e.Id, e.Rev, e.Deleted, e.Purged, e.TrashRoot, e.CascadeGroup, e.DeletedAt, e.DeletedDevice,
            e.CreatedAt, e.UpdatedAt, e.ShortCode, e.Data);
        await c.ExecuteNonQueryAsync(Ct);
    }

    public async Task AddHistoryAsync(HistoryEntry h)
    {
        await using NpgsqlCommand c = Cmd("INSERT INTO history (rev, entity_type, entity_id, at, occurred_at, client_id, device_name, origin, action, changes) VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)",
            h.Rev, h.EntityType, h.EntityId, h.At, h.OccurredAt, h.ClientId, h.DeviceName, h.Origin, h.Action, h.Changes);
        await c.ExecuteNonQueryAsync(Ct);
    }

    public void Emit(string eventType, JsonObject payload) => _events.Add((eventType, payload));

    public async Task SaveMutationAsync(Guid id, JsonObject result)
    {
        await using NpgsqlCommand c = Cmd("INSERT INTO mutations (id, result, created_at) VALUES ($1, $2, $3)", id, result, Now);
        await c.ExecuteNonQueryAsync(Ct);
    }

    public async Task SetMetaAsync(string key, string value)
    {
        await using NpgsqlCommand c = Cmd("INSERT INTO meta (key, value) VALUES ($1, $2) ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value", key, value);
        await c.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Writes buffered events to the outbox inside the same transaction (S-4).</summary>
    public async Task FlushEventsAsync()
    {
        if (Changed.Count > 0)
        {
            List<ChangedRef> distinct = Changed.GroupBy(x => (x.Type, x.Id)).Select(g => g.Last()).ToList();
            JsonArray arr = new();
            foreach (ChangedRef c in distinct)
                arr.Add(new JsonObject { ["t"] = c.Type, ["id"] = Fmt.G(c.Id), ["rev"] = c.Rev, ["deleted"] = c.Deleted });
            _events.Insert(0, ("RevCommitted", new JsonObject { ["latestRev"] = Changed.Max(x => x.Rev), ["changed"] = arr }));
        }
        foreach ((string type, JsonObject payload) in _events)
        {
            await using NpgsqlCommand c = Cmd("INSERT INTO outbox (type, payload) VALUES ($1, $2)", type, payload);
            await c.ExecuteNonQueryAsync(Ct);
        }
    }
}
