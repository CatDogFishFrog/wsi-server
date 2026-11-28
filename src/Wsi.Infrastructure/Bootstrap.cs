using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wsi.Application;
using Wsi.Domain;

namespace Wsi.Infrastructure;

/// <summary>Applies embedded SQL migrations in order under a database-wide advisory lock.</summary>
public sealed class MigrationRunner(NpgsqlDataSource dataSource, ILogger<MigrationRunner> log)
{
    private const long LockKey = 0x5753_4900_0002;

    public async Task<IReadOnlyList<string>> RunAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await Exec(conn, "SELECT pg_advisory_lock(" + LockKey + ")", ct);
        var applied = new List<string>();
        try
        {
            await Exec(conn, "CREATE TABLE IF NOT EXISTS schema_migrations (version text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())", ct);
            var done = new HashSet<string>();
            await using (var cmd = new NpgsqlCommand("SELECT version FROM schema_migrations", conn))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) done.Add(r.GetString(0));

            var asm = Assembly.GetExecutingAssembly();
            var scripts = asm.GetManifestResourceNames().Where(n => n.EndsWith(".sql", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal);
            foreach (var res in scripts)
            {
                var version = res[(res.LastIndexOf("Migrations.", StringComparison.Ordinal) + "Migrations.".Length)..];
                if (done.Contains(version)) continue;
                using var reader = new StreamReader(asm.GetManifestResourceStream(res)!);
                var sql = await reader.ReadToEndAsync(ct);
                await using var tx = await conn.BeginTransactionAsync(ct);
                await using (var cmd = new NpgsqlCommand(sql, conn, tx)) await cmd.ExecuteNonQueryAsync(ct);
                await using (var rec = new NpgsqlCommand("INSERT INTO schema_migrations (version) VALUES ($1)", conn, tx))
                {
                    rec.Parameters.Add(new NpgsqlParameter { Value = version });
                    await rec.ExecuteNonQueryAsync(ct);
                }
                await tx.CommitAsync(ct);
                applied.Add(version);
                log.LogInformation("Applied migration {Migration}", version);
            }
        }
        finally
        {
            await Exec(conn, "SELECT pg_advisory_unlock(" + LockKey + ")", CancellationToken.None);
        }
        return applied;
    }

    public async Task<IReadOnlyList<string>> AppliedAsync(CancellationToken ct)
    {
        var list = new List<string>();
        await using var cmd = dataSource.CreateCommand("SELECT version FROM schema_migrations ORDER BY version");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    private static async Task Exec(NpgsqlConnection c, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>
/// Copy of the epoch kept outside the database (contract 4.6). Line 1: the epoch; line 2: the highest revision seen.
/// The second line detects a database that was restored from an older backup of the same epoch.
/// </summary>
public sealed class EpochFile(WsiOptions options)
{
    private string PathOf => Path.Combine(options.FilesDir, "epoch");

    public (string? Epoch, long? Watermark) Read()
    {
        if (!File.Exists(PathOf)) return (null, null);
        var lines = File.ReadAllLines(PathOf);
        var epoch = lines.Length > 0 && lines[0].Trim().Length > 0 ? lines[0].Trim() : null;
        long? mark = lines.Length > 1 && long.TryParse(lines[1].Trim(), out var m) ? m : null;
        return (epoch, mark);
    }

    public void Write(Guid epoch, long watermark)
    {
        Directory.CreateDirectory(options.FilesDir);
        var tmp = PathOf + ".tmp";
        File.WriteAllText(tmp, Fmt.G(epoch) + "\n" + watermark + "\n");
        File.Move(tmp, PathOf, true);
    }
}

/// <summary>Creates instanceId / epoch at first start and renews the epoch when the database was replaced or rolled back.</summary>
public sealed class InstanceBootstrap(IStore store, InstanceInfo info, EpochFile epochFile, ILogger<InstanceBootstrap> log)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var (fileEpoch, watermark) = epochFile.Read();
        var latest = await store.WriteAsync(async tx =>
        {
            var instance = await tx.GetMetaAsync("instance_id");
            if (instance is null)
            {
                instance = Fmt.G(Guid.NewGuid());
                await tx.SetMetaAsync("instance_id", instance);
            }
            var dbEpoch = await tx.GetMetaAsync("epoch");
            var latestRev = await tx.LatestRevAsync();
            string epoch;
            if (dbEpoch is null)
            {
                epoch = Fmt.G(Guid.NewGuid());
                log.LogInformation("Initialising new database epoch {Epoch}", epoch);
            }
            else if (fileEpoch == dbEpoch && (watermark is null || latestRev >= watermark)) epoch = dbEpoch;
            else
            {
                epoch = Fmt.G(Guid.NewGuid());
                log.LogWarning("The database was replaced or restored (stored epoch {File}, database epoch {Db}, stored revision {Mark}, database revision {Rev}); new epoch {Epoch}",
                    fileEpoch, dbEpoch, watermark, latestRev, epoch);
            }
            if (epoch != dbEpoch) await tx.SetMetaAsync("epoch", epoch);
            info.InstanceId = Guid.Parse(instance);
            info.Epoch = Guid.Parse(epoch);
            return latestRev;
        }, ct);
        epochFile.Write(info.Epoch, latest);
    }
}

/// <summary>Keeps the revision watermark of the epoch file current while the server runs.</summary>
public sealed class EpochWatermarkService(IStore store, InstanceInfo info, EpochFile epochFile, ILogger<EpochWatermarkService> log) : BackgroundService
{
    private long _written = -1;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await FlushAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Could not update the epoch file"); }
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct); } catch (OperationCanceledException) { }
        }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        try { await FlushAsync(CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or Npgsql.NpgsqlException) { log.LogWarning(ex, "Could not update the epoch file on shutdown"); }
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        var latest = await store.ReadAsync(tx => tx.LatestRevAsync(), ct);
        if (latest == _written) return;
        epochFile.Write(info.Epoch, latest);
        _written = latest;
    }
}
