using System.Text;
using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Typed configuration (X-5); filled once from the environment by the host.</summary>
public sealed class WsiOptions
{
    public string AppPassword { get; set; } = "";
    public string DefaultCurrency { get; set; } = "UAH";
    public int TrashRetentionDays { get; set; } = 30;
    public long MaxUploadBytes { get; set; }
    public string BackupCron { get; set; } = "0 3 * * *";
    public int BackupKeep { get; set; } = 14;
    public string TimeZone { get; set; } = "Europe/Kyiv";
    public string FilesDir { get; set; } = "/data/files";
    public string BackupsDir { get; set; } = "/data/backups";
    public required string ServerVersion { get; set; }
    public required string ServerApiVersion { get; set; }
    public int PushMaxMutations { get; set; } = 200;
    public int ChangesMaxLimit { get; set; } = 2000;
}

/// <summary>Identity of this database (Server API section 4.6); set during startup.</summary>
public sealed class InstanceInfo
{
    public Guid InstanceId { get; set; }
    public Guid Epoch { get; set; }
}

public interface IFileStorage
{
    Task<StagedFile> StageAsync(Stream input, long? maxBytes, CancellationToken ct);
    /// <summary>Moves the staged file into the content-addressed store (or drops it when the content already exists).</summary>
    void Commit(StagedFile file);
    void Discard(StagedFile file);
    Stream? OpenBlob(string sha256);
    string? ThumbPath(Guid attachmentId, int size);
}

public sealed record StagedFile(string Path, string Sha256, long Size);

public interface IBlobGc
{
    Task CollectAsync(CancellationToken ct = default);
}

public sealed record StatusInfo(long Items, long Locations, long Projects, long Attachments, long FilesBytes, long FreeBytes, DateTime? LastBackupAt);

public interface IStatusProvider
{
    Task<StatusInfo> GetAsync(CancellationToken ct);
}

/// <summary>Processes one mutation of the push batch (S-5) inside its own transaction.</summary>
public sealed class PushService(IStore store, EntityWriter writer, RulesRegistry rules, UpsertCommand upsert, TrashCommands trash,
    StockCommand stock, PurchaseReceiveCommand receive, WsiOptions options)
{
    public async Task<JsonObject> PushAsync(JsonObject body, ActorContext actor, CancellationToken ct)
    {
        if (body["mutations"] is not JsonArray list) throw new DomainException(ErrorCodes.BadRequest, "mutations array is required");
        if (list.Count > options.PushMaxMutations)
            throw new DomainException(ErrorCodes.ValidationFailed, $"At most {options.PushMaxMutations} mutations per request",
                new JsonObject { ["fieldErrors"] = new JsonObject { ["mutations"] = "too_many" } });
        List<JsonObject> mutations = new();
        foreach (JsonNode? n in list)
        {
            if (n is not JsonObject m || m.GuidOf("mutationId") is null)
                throw new DomainException(ErrorCodes.ValidationFailed, "Every mutation needs a valid mutationId",
                    new JsonObject { ["fieldErrors"] = new JsonObject { ["mutations"] = "invalid_mutation_id" } });
            mutations.Add(m);
        }

        Dictionary<Guid, string> statuses = new();
        JsonArray results = new();
        foreach (JsonObject m in mutations)
        {
            Guid id = m.GuidOf("mutationId")!.Value;
            JsonObject res = await ProcessAsync(m, id, statuses, actor, ct);
            statuses[id] = res.Str("status")!;
            results.Add(res);
        }
        return new JsonObject { ["results"] = results };
    }

    private async Task<JsonObject> ProcessAsync(JsonObject m, Guid id, Dictionary<Guid, string> statuses, ActorContext actor, CancellationToken ct)
    {
        string? type = m.Str("type");
        string? entityType = m.Str("entityType");
        Guid? entityId = m.GuidOf("id");
        try
        {
            List<Guid> deps = m["dependsOn"] is JsonArray ? m.Guids("dependsOn") : [];
            foreach (Guid dep in deps)
            {
                bool ok = statuses.TryGetValue(dep, out string? st)
                    ? st is "applied" or "duplicate"
                    : await store.ReadAsync(async tx => await tx.GetMutationAsync(dep) is not null, ct);
                if (!ok)
                    return Result(id, "skipped", null, entityType, entityId,
                        Error(ErrorCodes.DependencyFailed, $"Dependency {dep} did not succeed", null));
            }

            DateTime? occurred = null;
            if (!m["occurredAt"].IsNull())
            {
                if (!Fmt.TryParseTs(m.Str("occurredAt"), out DateTime o))
                    return Result(id, "rejected", null, entityType, entityId,
                        Error(ErrorCodes.ValidationFailed, "occurredAt must be a timestamp", new JsonObject
                        { ["fieldErrors"] = new JsonObject { ["occurredAt"] = "invalid_timestamp" } }));
                occurred = o;
            }

            return await store.WriteAsync(async tx =>
            {
                StoredMutation? stored = await tx.GetMutationAsync(id);
                if (stored is not null)
                {
                    JsonObject dup = (JsonObject)stored.Result.DeepClone();
                    dup["status"] = "duplicate";
                    return dup;
                }
                OpContext ctx = new()
                {
                    Tx = tx, Actor = actor, OccurredAt = occurred ?? tx.Now, MutationId = id, Writer = writer, Rules = rules,
                };
                Entity entity = await ExecuteAsync(ctx, type, m);
                JsonObject res = Result(id, "applied", entity.Rev, entity.Type, entity.Id, null);
                await tx.SaveMutationAsync(id, res);
                return res;
            }, ct);
        }
        catch (MutationException ex)
        {
            JsonObject res = Result(id, ex.Status, null, entityType, entityId, Error(ex.Code, ex.Message, ex.Details));
            if (ex.ConflictingFields is not null) res["conflictingFields"] = ex.ConflictingFields;
            if (ex.Current is not null) res["current"] = ex.Current;
            return res;
        }
    }

    private async Task<Entity> ExecuteAsync(OpContext c, string? type, JsonObject m)
    {
        switch (type)
        {
            case "upsert":
            {
                (string et, Guid id) = Target(m);
                long? baseRev = null;
                if (!m["baseRev"].IsNull())
                    baseRev = m.Long("baseRev") ?? throw MutationException.Validation("baseRev", "must_be_integer");
                if (m["fields"] is not JsonObject fields) throw MutationException.Validation("fields", "required");
                return await upsert.ExecuteAsync(c, et, id, baseRev, fields);
            }
            case "delete":
            {
                (string et, Guid id) = Target(m);
                return await trash.DeleteAsync(c, et, id);
            }
            case "restore":
            {
                (string et, Guid id) = Target(m);
                return await trash.RestoreAsync(c, et, id);
            }
            case "stock":
                return await stock.ExecuteAsync(c, m);
            case "purchase.receive":
                return await receive.ExecuteAsync(c, m);
            default:
                throw MutationException.Validation("type", "unknown_mutation_type");
        }
    }

    private static (string, Guid) Target(JsonObject m)
    {
        string? et = m.Str("entityType");
        if (et is null || !EntityTypes.IsKnown(et)) throw MutationException.Validation("entityType", "unknown_entity_type");
        Guid id = m.GuidOf("id") ?? throw MutationException.Validation("id", "invalid_uuid");
        return (et, id);
    }

    private static JsonObject Error(string code, string message, JsonObject? details) =>
        new() { ["code"] = code, ["message"] = message, ["details"] = details };

    private static JsonObject Result(Guid id, string status, long? rev, string? entityType, Guid? entityId, JsonObject? error) => new()
    {
        ["mutationId"] = Fmt.G(id), ["status"] = status, ["rev"] = rev, ["entityType"] = entityType,
        ["id"] = JsonX.FromGuid(entityId), ["error"] = error, ["conflictingFields"] = null, ["current"] = null,
    };
}

public sealed class SyncService(IStore store, InstanceInfo info, WsiOptions options)
{
    public async Task<JsonObject> ChangesAsync(long since, int? limit, Guid? epoch, Guid? instanceId, CancellationToken ct)
    {
        if (since < 0) throw new DomainException(ErrorCodes.BadRequest, "since must be >= 0");
        int take = limit ?? 500;
        if (take < 1) throw new DomainException(ErrorCodes.BadRequest, "limit must be >= 1");
        take = Math.Min(take, options.ChangesMaxLimit);
        if ((epoch is not null && epoch != info.Epoch) || (instanceId is not null && instanceId != info.InstanceId))
            throw new DomainException(ErrorCodes.ResyncRequired, "Server epoch or instanceId differs");
        return await store.ReadAsync(async tx =>
        {
            long latest = await tx.LatestRevAsync();
            if (since > latest) throw new DomainException(ErrorCodes.ResyncRequired, "since is ahead of the server");
            IReadOnlyList<Entity> rows = await tx.ChangesAfterAsync(since, take + 1);
            bool more = rows.Count > take;
            List<Entity> page = rows.Take(take).ToList();
            JsonArray changes = new();
            foreach (Entity e in page)
                changes.Add(new JsonObject
                {
                    ["entityType"] = e.Type, ["id"] = Fmt.G(e.Id), ["rev"] = e.Rev, ["deleted"] = e.Deleted || e.Purged,
                    ["data"] = e.Deleted || e.Purged ? null : e.ToSyncData(),
                });
            return new JsonObject
            {
                ["instanceId"] = Fmt.G(info.InstanceId), ["epoch"] = Fmt.G(info.Epoch), ["serverTime"] = Fmt.Ts(DateTime.UtcNow),
                ["changes"] = changes, ["nextRev"] = page.Count > 0 ? page[^1].Rev : since, ["latestRev"] = latest, ["hasMore"] = more,
            };
        }, ct);
    }

    public async Task<JsonObject> StatusAsync(IStatusProvider status, CancellationToken ct)
    {
        StatusInfo s = await status.GetAsync(ct);
        long latest = await store.ReadAsync(tx => tx.LatestRevAsync(), ct);
        return new JsonObject
        {
            ["counts"] = new JsonObject
            {
                ["items"] = s.Items, ["locations"] = s.Locations, ["projects"] = s.Projects, ["attachments"] = s.Attachments,
            },
            ["storage"] = new JsonObject { ["filesBytes"] = s.FilesBytes, ["freeBytes"] = s.FreeBytes },
            ["latestRev"] = latest,
            ["lastBackupAt"] = s.LastBackupAt is null ? null : Fmt.Ts(s.LastBackupAt.Value),
            ["serverTime"] = Fmt.Ts(DateTime.UtcNow),
        };
    }

    public JsonObject Meta() => new()
    {
        ["name"] = "Workshop Inventory Server", ["serverVersion"] = options.ServerVersion,
        ["contractVersion"] = options.ServerApiVersion, ["instanceId"] = Fmt.G(info.InstanceId), ["epoch"] = Fmt.G(info.Epoch),
        ["authRequired"] = true,
        ["features"] = JsonX.ArrayOf(new[] { "sync", "attachments", "search", "labels", "import", "export", "backup", "history", "trash" }),
        ["defaultCurrency"] = options.DefaultCurrency, ["trashRetentionDays"] = options.TrashRetentionDays,
        ["limits"] = new JsonObject { ["pushMaxMutations"] = options.PushMaxMutations, ["changesMaxLimit"] = options.ChangesMaxLimit },
    };
}

public sealed class HistoryService(IStore store)
{
    public async Task<JsonObject> ListAsync(string? entityType, Guid? entityId, int limit, string? before, CancellationToken ct)
    {
        if (entityType is null || !EntityTypes.IsKnown(entityType) || entityId is null)
            throw new DomainException(ErrorCodes.BadRequest, "entityType and entityId are required");
        long? beforeId = null;
        if (before is not null)
        {
            if (!long.TryParse(before, out long b)) throw new DomainException(ErrorCodes.BadRequest, "Invalid cursor");
            beforeId = b;
        }
        limit = Math.Clamp(limit, 1, 200);
        IReadOnlyList<HistoryEntry> rows = await store.ReadAsync(tx => tx.HistoryPageAsync(entityType, entityId.Value, limit + 1, beforeId), ct);
        List<HistoryEntry> page = rows.Take(limit).ToList();
        JsonArray entries = new();
        foreach (HistoryEntry h in page)
            entries.Add(new JsonObject
            {
                ["id"] = h.Id.ToString(), ["at"] = Fmt.Ts(h.At), ["deviceName"] = h.DeviceName, ["origin"] = h.Origin,
                ["action"] = h.Action, ["changes"] = h.Changes.DeepClone(),
            });
        return new JsonObject
        {
            ["entries"] = entries, ["nextCursor"] = rows.Count > limit ? page[^1].Id.ToString() : null,
        };
    }
}

public sealed class TrashService(IStore store, IBlobGc gc, WsiOptions options)
{
    public async Task<JsonObject> ListAsync(string? entityType, int limit, string? cursor, CancellationToken ct)
    {
        if (entityType is not null && !EntityTypes.IsKnown(entityType))
            throw new DomainException(ErrorCodes.BadRequest, "Unknown entityType");
        TrashCursor? after = null;
        if (cursor is not null)
        {
            try
            {
                string[] parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|');
                after = new TrashCursor(new DateTime(long.Parse(parts[0]), DateTimeKind.Utc), parts[1], Guid.Parse(parts[2]));
            }
            catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or OverflowException)
            {
                throw new DomainException(ErrorCodes.BadRequest, "Invalid cursor");
            }
        }
        limit = Math.Clamp(limit, 1, 200);
        return await store.ReadAsync(async tx =>
        {
            IReadOnlyList<Entity> rows = await tx.TrashPageAsync(entityType, limit + 1, after);
            List<Entity> page = rows.Take(limit).ToList();
            Dictionary<Guid, Entity> items = (await tx.GetManyAsync(EntityTypes.Item, page.Select(e => e.Data.GuidOf("itemId")).Where(g => g != null)
                .Select(g => g!.Value).Distinct().ToList())).ToDictionary(i => i.Id);
            JsonArray entries = new();
            foreach (Entity e in page)
                entries.Add(new JsonObject
                {
                    ["entityType"] = e.Type, ["id"] = Fmt.G(e.Id), ["title"] = Title(e, items),
                    ["deletedAt"] = Fmt.Ts(e.DeletedAt ?? e.UpdatedAt), ["deviceName"] = e.DeletedDevice,
                });
            string? next = null;
            if (rows.Count > limit)
            {
                Entity last = page[^1];
                next = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{(last.DeletedAt ?? last.UpdatedAt).Ticks}|{last.Type}|{last.Id}"));
            }
            return new JsonObject { ["entries"] = entries, ["nextCursor"] = next };
        }, ct);
    }

    private static string Title(Entity e, Dictionary<Guid, Entity> items)
    {
        foreach (string f in new[] { "name", "fileName", "title", "symbol" })
            if (e.Data.Str(f) is { Length: > 0 } s) return s;
        if (e.Data.GuidOf("itemId") is { } i && items.TryGetValue(i, out Entity? item) && item.Data.Str("name") is { } n) return n;
        return $"{e.Type} {e.Id.ToString()[..8]}";
    }

    /// <summary>Irreversibly removes a trash entry (with its cascade group); tombstones stay (Server API section 4.1).</summary>
    public async Task PurgeAsync(string entityType, Guid id, CancellationToken ct)
    {
        if (!EntityTypes.IsKnown(entityType)) throw new DomainException(ErrorCodes.NotFound, "Unknown entity type");
        await store.WriteAsync(async tx =>
        {
            Entity? e = await tx.GetAsync(entityType, id);
            if (e is null || e.Purged || !e.Deleted || !e.TrashRoot)
                throw new DomainException(ErrorCodes.NotFound, "Entity is not in the trash");
            await PurgeGroupAsync(tx, e);
            return 0;
        }, ct);
        await gc.CollectAsync(ct);
    }

    public static async Task PurgeGroupAsync(ITx tx, Entity root)
    {
        List<Entity> all = new() { root };
        if (root.CascadeGroup is { } g)
            all.AddRange((await tx.ListByCascadeGroupAsync(g)).Where(x => !(x.Type == root.Type && x.Id == root.Id)));
        foreach (Entity x in all.Where(x => x.Deleted && !x.Purged))
        {
            x.Purged = true;
            x.Data = new JsonObject();
            await tx.SaveAsync(x, false);
        }
    }

    /// <summary>Background clean-up of entries older than the retention period.</summary>
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-options.TrashRetentionDays);
        int count = 0;
        while (true)
        {
            int n = await store.WriteAsync(async tx =>
            {
                IReadOnlyList<Entity> old = await tx.TrashOlderThanAsync(cutoff, 100);
                foreach (Entity r in old) await PurgeGroupAsync(tx, r);
                return old.Count;
            }, ct);
            count += n;
            if (n == 0) break;
        }
        if (count > 0) await gc.CollectAsync(ct);
        return count;
    }
}
