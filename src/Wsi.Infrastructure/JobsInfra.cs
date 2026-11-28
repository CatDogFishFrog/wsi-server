using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wsi.Application;

namespace Wsi.Infrastructure;

public sealed class PgJobQueue(NpgsqlDataSource ds) : IJobQueue
{
    public async Task<Guid> EnqueueAsync(string kind, JsonObject payload, CancellationToken ct)
    {
        Guid id = Guid.NewGuid();
        await using NpgsqlCommand c = ds.CreateCommand("INSERT INTO jobs (id, kind, payload, status) VALUES ($1, $2, $3::jsonb, 'queued')");
        c.Parameters.Add(new NpgsqlParameter { Value = id });
        c.Parameters.Add(new NpgsqlParameter { Value = kind });
        c.Parameters.Add(new NpgsqlParameter { Value = payload.ToJsonString() });
        await c.ExecuteNonQueryAsync(ct);
        return id;
    }

    public async Task<JobInfo?> GetAsync(Guid id, CancellationToken ct)
    {
        await using NpgsqlCommand c = ds.CreateCommand("SELECT id, kind, status, done, total, result::text, error FROM jobs WHERE id = $1");
        c.Parameters.Add(new NpgsqlParameter { Value = id });
        await using NpgsqlDataReader r = await c.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new JobInfo(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
            r.IsDBNull(5) ? null : (JsonObject)JsonNode.Parse(r.GetString(5))!, r.IsDBNull(6) ? null : r.GetString(6));
    }
}

/// <summary>Executes queued jobs with retries and crash recovery (S-5).</summary>
public sealed class JobRunner(NpgsqlDataSource ds, IEnumerable<IJobHandler> handlers, ILogger<JobRunner> log) : BackgroundService
{
    private const int MaxAttempts = 3;
    private const int Workers = 2;
    private readonly Dictionary<string, IJobHandler> _handlers = handlers.ToDictionary(h => h.Kind);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await using (NpgsqlCommand c = ds.CreateCommand("UPDATE jobs SET status = 'queued' WHERE status = 'running'"))
            await c.ExecuteNonQueryAsync(ct);
        await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => WorkerAsync(ct)));
    }

    private async Task WorkerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                (Guid Id, string Kind, JsonObject Payload, int Attempts)? job = await ClaimAsync(ct);
                if (job is null) { await Task.Delay(300, ct); continue; }
                await RunAsync(job.Value, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { log.LogError(ex, "Job worker loop failed"); await Task.Delay(2000, CancellationToken.None); }
        }
    }

    private async Task<(Guid Id, string Kind, JsonObject Payload, int Attempts)?> ClaimAsync(CancellationToken ct)
    {
        await using NpgsqlCommand c = ds.CreateCommand(@"UPDATE jobs SET status = 'running', attempts = attempts + 1, updated_at = now()
            WHERE id = (SELECT id FROM jobs WHERE status = 'queued' AND next_attempt_at <= now() ORDER BY created_at FOR UPDATE SKIP LOCKED LIMIT 1)
            RETURNING id, kind, payload::text, attempts");
        await using NpgsqlDataReader r = await c.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return (r.GetGuid(0), r.GetString(1), (JsonObject)JsonNode.Parse(r.GetString(2))!, r.GetInt32(3));
    }

    private async Task RunAsync((Guid Id, string Kind, JsonObject Payload, int Attempts) job, CancellationToken ct)
    {
        try
        {
            if (!_handlers.TryGetValue(job.Kind, out IJobHandler? handler)) throw new InvalidOperationException($"No handler for job kind {job.Kind}");
            JsonObject? result = await handler.RunAsync(new JobContext(job.Id, job.Payload, (done, total) => ReportAsync(job.Id, done, total)), ct);
            await using NpgsqlCommand c = ds.CreateCommand("UPDATE jobs SET status = 'succeeded', result = $2::jsonb, error = NULL, updated_at = now() WHERE id = $1");
            c.Parameters.Add(new NpgsqlParameter { Value = job.Id });
            c.Parameters.Add(new NpgsqlParameter { Value = (result ?? new JsonObject()).ToJsonString() });
            await c.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await using NpgsqlCommand c = ds.CreateCommand("UPDATE jobs SET status = 'queued', attempts = attempts - 1 WHERE id = $1");
            c.Parameters.Add(new NpgsqlParameter { Value = job.Id });
            await c.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Job {JobId} ({Kind}) failed on attempt {Attempt}", job.Id, job.Kind, job.Attempts);
            bool final = job.Attempts >= MaxAttempts;
            await using NpgsqlCommand c = ds.CreateCommand("UPDATE jobs SET status = $2, error = $3, next_attempt_at = now() + make_interval(secs => $4), updated_at = now() WHERE id = $1");
            c.Parameters.Add(new NpgsqlParameter { Value = job.Id });
            c.Parameters.Add(new NpgsqlParameter { Value = final ? "failed" : "queued" });
            c.Parameters.Add(new NpgsqlParameter { Value = ex.Message });
            c.Parameters.Add(new NpgsqlParameter { Value = (double)(5 * Math.Pow(2, job.Attempts)) });
            await c.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private async Task ReportAsync(Guid id, long done, long total)
    {
        await using NpgsqlCommand c = ds.CreateCommand("UPDATE jobs SET done = $2, total = $3, updated_at = now() WHERE id = $1");
        c.Parameters.Add(new NpgsqlParameter { Value = id });
        c.Parameters.Add(new NpgsqlParameter { Value = done });
        c.Parameters.Add(new NpgsqlParameter { Value = total });
        await c.ExecuteNonQueryAsync();
    }
}
