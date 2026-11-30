using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wsi.Application;
using Wsi.Application.Search;
using Wsi.Domain;

namespace Wsi.Infrastructure;

/// <summary>Delivers outbox events to subscribers in order (S-4); at-least-once, restarts pick up undelivered events.</summary>
public sealed class OutboxDispatcher(NpgsqlDataSource ds, IEnumerable<IEventSubscriber> subscribers, ILogger<OutboxDispatcher> log)
    : IPostCommitHook
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IEventSubscriber[] _subs = subscribers.ToArray();

    public Task AfterCommitAsync(CancellationToken ct) => DispatchPendingAsync(ct);

    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            while (true)
            {
                List<OutboxEvent> batch = new();
                await using (NpgsqlCommand c = ds.CreateCommand("SELECT id, type, payload::text FROM outbox WHERE dispatched_at IS NULL ORDER BY id LIMIT 100"))
                await using (NpgsqlDataReader r = await c.ExecuteReaderAsync(ct))
                    while (await r.ReadAsync(ct))
                        batch.Add(new OutboxEvent(r.GetInt64(0), r.GetString(1), (JsonObject)JsonNode.Parse(r.GetString(2))!));
                if (batch.Count == 0) return;
                foreach (OutboxEvent ev in batch)
                {
                    try
                    {
                        foreach (IEventSubscriber s in _subs.Where(s => s.Handles(ev.Type))) await s.HandleAsync(ev, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        log.LogError(ex, "Delivery of event {EventId} ({Type}) failed; will retry", ev.Id, ev.Type);
                        return;
                    }
                    await using NpgsqlCommand u = ds.CreateCommand("UPDATE outbox SET dispatched_at = now() WHERE id = $1");
                    u.Parameters.Add(new NpgsqlParameter { Value = ev.Id });
                    await u.ExecuteNonQueryAsync(ct);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}

public sealed class OutboxWorker(OutboxDispatcher dispatcher, ILogger<OutboxWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await dispatcher.DispatchPendingAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Outbox dispatch loop failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { }
        }
    }
}

/// <summary>Keeps the in-memory search model in sync with committed changes.</summary>
public sealed class CatalogSubscriber(CatalogModel model, IStore store) : IEventSubscriber
{
    public bool Handles(string t) => t == "RevCommitted";

    public async Task HandleAsync(OutboxEvent ev, CancellationToken ct)
    {
        if (ev.Payload["changed"] is not JsonArray changed) return;
        foreach (IGrouping<string, JsonObject> group in changed.OfType<JsonObject>().GroupBy(c => c.Str("t")!))
        {
            if (!CatalogModel.TrackedTypes.Contains(group.Key)) continue;
            List<Guid> ids = group.Select(g => g.GuidOf("id")!.Value).Distinct().ToList();
            Dictionary<Guid, Entity> entities = (await store.ReadAsync(tx => tx.GetManyAsync(group.Key, ids), ct)).ToDictionary(e => e.Id);
            foreach (Guid id in ids) model.Apply(group.Key, id, entities.GetValueOrDefault(id));
        }
    }
}

/// <summary>Fan-out of "latest revision" notifications to SSE connections (Server API section 4.5).</summary>
public sealed class SseHub(InstanceInfo info) : IEventSubscriber
{
    private readonly object _lock = new();
    private readonly List<Channel<long>> _channels = [];

    public bool Handles(string t) => t == "RevCommitted";

    public Task HandleAsync(OutboxEvent ev, CancellationToken ct)
    {
        long latest = ev.Payload.Long("latestRev") ?? 0;
        lock (_lock)
            foreach (Channel<long> c in _channels) c.Writer.TryWrite(latest);
        return Task.CompletedTask;
    }

    public (ChannelReader<long> Reader, IDisposable Subscription) Subscribe()
    {
        Channel<long> ch = Channel.CreateBounded<long>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_lock) _channels.Add(ch);
        return (ch.Reader, new Unsub(() => { lock (_lock) _channels.Remove(ch); }));
    }

    public Guid Epoch => info.Epoch;

    private sealed class Unsub(Action a) : IDisposable
    {
        public void Dispose() => a();
    }
}

/// <summary>Queues thumbnail generation for new attachments (S-6).</summary>
public sealed class AttachmentProcessingSubscriber(IJobQueue jobs) : IEventSubscriber
{
    public bool Handles(string t) => t == "AttachmentCreated";

    public async Task HandleAsync(OutboxEvent ev, CancellationToken ct) =>
        await jobs.EnqueueAsync("attachment_processing", new JsonObject { ["attachmentId"] = ev.Payload.Str("id") }, ct);
}
