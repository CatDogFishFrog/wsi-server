using System.Diagnostics;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Wsi.Application;
using Wsi.Domain;

namespace Wsi.Infrastructure;

/// <summary>Reads image metadata and generates 256/1024 px thumbnails (contract 9.2-9.3).</summary>
public sealed class AttachmentProcessingHandler(IStore store, FileStorage files, EntityWriter writer, RulesRegistry rules,
    ILogger<AttachmentProcessingHandler> log) : IJobHandler
{
    public static readonly int[] Sizes = [256, 1024];
    public string Kind => "attachment_processing";

    public async Task<JsonObject?> RunAsync(JobContext job, CancellationToken ct)
    {
        var id = job.Payload.GuidOf("attachmentId")!.Value;
        var att = await store.ReadAsync(tx => tx.GetAsync(EntityTypes.Attachment, id), ct);
        if (att is null || !att.Live) return new JsonObject { ["skipped"] = true };
        var sha = att.Data.Str("sha256")!;
        (int w, int h)? dims = null;
        try
        {
            await using var stream = files.OpenBlob(sha) ?? throw new FileNotFoundException("Blob is missing", sha);
            var options = new DecoderOptions { MaxFrames = 1 };
            using var image = await Image.LoadAsync<Rgba32>(options, stream, ct);
            image.Mutate(x => x.AutoOrient());
            dims = (image.Width, image.Height);
            var alpha = HasTransparency(image);
            foreach (var size in Sizes)
            {
                var scale = Math.Min(1.0, (double)size / Math.Max(image.Width, image.Height));
                var tw = Math.Max(1, (int)Math.Round(image.Width * scale));
                var th = Math.Max(1, (int)Math.Round(image.Height * scale));
                using var thumb = scale < 1.0 ? image.Clone(x => x.Resize(tw, th, KnownResamplers.Lanczos3)) : image.Clone();
                var ext = alpha ? "png" : "jpg";
                var tmp = Path.Combine(files.TempDir, Guid.NewGuid().ToString("N") + ".thumb");
                await using (var o = File.Create(tmp))
                {
                    if (alpha) await thumb.SaveAsync(o, new PngEncoder(), ct);
                    else await thumb.SaveAsync(o, new JpegEncoder { Quality = 82 }, ct);
                }
                foreach (var old in new[] { "jpg", "png" }) File.Delete(files.NewThumbPath(id, size, old));
                File.Move(tmp, files.NewThumbPath(id, size, ext), true);
            }
        }
        catch (Exception ex) when (ex is ImageFormatException or NotSupportedException or InvalidOperationException && ex is not FileNotFoundException)
        {
            log.LogInformation("Attachment {Id} is not a supported image ({Reason}); no thumbnail", id, ex.Message);
            return new JsonObject { ["thumbnail"] = false };
        }

        await store.WriteAsync(async tx =>
        {
            var e = await tx.GetAsync(EntityTypes.Attachment, id);
            if (e is null || !e.Live) return 0;
            var ctx = new OpContext { Tx = tx, Actor = ActorContext.System("thumbnailer"), OccurredAt = tx.Now, Writer = writer, Rules = rules };
            await writer.ModifyAsync(ctx, e, d =>
            {
                d["width"] = dims!.Value.w;
                d["height"] = dims.Value.h;
                d["hasThumbnail"] = true;
            });
            return 0;
        }, ct);
        return new JsonObject { ["thumbnail"] = true };
    }

    private static bool HasTransparency(Image<Rgba32> image)
    {
        var found = false;
        image.ProcessPixelRows(acc =>
        {
            for (var y = 0; y < acc.Height && !found; y++)
                foreach (var px in acc.GetRowSpan(y))
                    if (px.A < 255) { found = true; break; }
        });
        return found;
    }
}

/// <summary>Database backups with pg_dump (custom format), retention and listing (contract 11.4).</summary>
public sealed class BackupHandler(NpgsqlDataSource ds, string connectionString, WsiOptions options, ILogger<BackupHandler> log) : IJobHandler
{
    public string Kind => "backup";

    public async Task<JsonObject?> RunAsync(JobContext job, CancellationToken ct)
    {
        var kind = job.Payload.Str("kind") ?? "manual";
        Directory.CreateDirectory(options.BackupsDir);
        var now = DateTime.UtcNow;
        var name = $"wsi-{now:yyyyMMdd-HHmmss}.dump";
        var path = Path.Combine(options.BackupsDir, name);
        var tmp = path + ".part";
        var csb = new NpgsqlConnectionStringBuilder(connectionString);
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("PG_DUMP_PATH") ?? "pg_dump")
        {
            RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false,
        };
        foreach (var a in new[] { "--format=custom", "--no-owner", "-h", csb.Host ?? "localhost", "-p", csb.Port.ToString(), "-U", csb.Username ?? "postgres", "-d", csb.Database ?? "postgres", "-f", tmp })
            psi.ArgumentList.Add(a);
        psi.Environment["PGPASSWORD"] = csb.Password ?? "";
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start pg_dump");
        var stderr = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0)
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            throw new InvalidOperationException($"pg_dump failed with exit code {proc.ExitCode}: {(await stderr).Trim()}");
        }
        File.Move(tmp, path, true);
        var size = new FileInfo(path).Length;
        var id = Guid.NewGuid();
        await using (var c = ds.CreateCommand("INSERT INTO backups (id, file_name, created_at, size_bytes, kind) VALUES ($1,$2,$3,$4,$5)"))
        {
            c.Parameters.Add(new NpgsqlParameter { Value = id });
            c.Parameters.Add(new NpgsqlParameter { Value = name });
            c.Parameters.Add(new NpgsqlParameter { Value = now });
            c.Parameters.Add(new NpgsqlParameter { Value = size });
            c.Parameters.Add(new NpgsqlParameter { Value = kind });
            await c.ExecuteNonQueryAsync(ct);
        }
        log.LogInformation("Backup {File} created ({Size} bytes, {Kind})", name, size, kind);
        await ApplyRetentionAsync(ct);
        return new JsonObject { ["backupId"] = Fmt.G(id), ["fileName"] = name, ["sizeBytes"] = size };
    }

    /// <summary>Keeps the newest <see cref="WsiOptions.BackupKeep"/> scheduled backups; manual ones are never removed automatically.</summary>
    private async Task ApplyRetentionAsync(CancellationToken ct)
    {
        var old = new List<(Guid Id, string File)>();
        await using (var c = ds.CreateCommand("SELECT id, file_name FROM backups WHERE kind = 'scheduled' ORDER BY created_at DESC OFFSET $1"))
        {
            c.Parameters.Add(new NpgsqlParameter { Value = options.BackupKeep });
            await using var r = await c.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) old.Add((r.GetGuid(0), r.GetString(1)));
        }
        foreach (var (id, file) in old)
        {
            var p = Path.Combine(options.BackupsDir, file);
            if (File.Exists(p)) File.Delete(p);
            await using var d = ds.CreateCommand("DELETE FROM backups WHERE id = $1");
            d.Parameters.Add(new NpgsqlParameter { Value = id });
            await d.ExecuteNonQueryAsync(ct);
        }
    }
}

public sealed class PgBackupCatalog(NpgsqlDataSource ds)
{
    public async Task<JsonArray> ListAsync(CancellationToken ct)
    {
        var arr = new JsonArray();
        await using var c = ds.CreateCommand("SELECT id, created_at, size_bytes, kind FROM backups ORDER BY created_at DESC");
        await using var r = await c.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            arr.Add(new JsonObject
            {
                ["id"] = Fmt.G(r.GetGuid(0)), ["createdAt"] = Fmt.Ts(DateTime.SpecifyKind(r.GetDateTime(1), DateTimeKind.Utc)),
                ["sizeBytes"] = r.GetInt64(2), ["kind"] = r.GetString(3),
            });
        return arr;
    }
}

/// <summary>Schedules backups by cron and performs periodic housekeeping.</summary>
public sealed class MaintenanceService(NpgsqlDataSource ds, IJobQueue jobs, TrashService trash, FileImportStore imports, WsiOptions options,
    ILogger<MaintenanceService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        CronExpression? cron = null;
        try { cron = CronExpression.Parse(options.BackupCron); }
        catch (FormatException ex) { log.LogError(ex, "BACKUP_CRON '{Cron}' is invalid; scheduled backups are disabled", options.BackupCron); }
        TimeZoneInfo tz;
        try { tz = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            log.LogWarning("Time zone {Tz} was not found; using UTC for the backup schedule", options.TimeZone);
            tz = TimeZoneInfo.Utc;
        }
        var lastMinute = DateTime.MinValue;
        var lastHousekeeping = DateTime.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz);
                var minute = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);
                if (cron is not null && minute != lastMinute && cron.Matches(minute))
                {
                    lastMinute = minute;
                    await jobs.EnqueueAsync("backup", new JsonObject { ["kind"] = "scheduled" }, ct);
                }
                if (DateTime.UtcNow - lastHousekeeping > TimeSpan.FromHours(1))
                {
                    lastHousekeeping = DateTime.UtcNow;
                    await HousekeepingAsync(ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Maintenance iteration failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(20), ct); } catch (OperationCanceledException) { }
        }
    }

    private async Task HousekeepingAsync(CancellationToken ct)
    {
        var purged = await trash.CleanupAsync(ct);
        if (purged > 0) log.LogInformation("Trash clean-up purged {Count} entries", purged);
        foreach (var sql in new[]
        {
            "DELETE FROM mutations WHERE created_at < now() - interval '200 days'",
            "DELETE FROM outbox WHERE dispatched_at IS NOT NULL AND dispatched_at < now() - interval '7 days'",
            "DELETE FROM jobs WHERE status IN ('succeeded','failed') AND updated_at < now() - interval '7 days'",
        })
        {
            await using var c = ds.CreateCommand(sql);
            await c.ExecuteNonQueryAsync(ct);
        }
        imports.DeleteOlderThan(TimeSpan.FromDays(7));
    }
}
