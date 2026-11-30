using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wsi.Application;
using Wsi.Domain;

namespace Wsi.Infrastructure;

/// <summary>Content-addressed blob store plus thumbnails on the file system (S-7).</summary>
public sealed class FileStorage : IFileStorage
{
    private readonly string _root;

    public FileStorage(WsiOptions options)
    {
        _root = options.FilesDir;
        Directory.CreateDirectory(TempDir);
        Directory.CreateDirectory(BlobsDir);
        Directory.CreateDirectory(ThumbsDir);
    }

    public string TempDir => Path.Combine(_root, "tmp");
    public string BlobsDir => Path.Combine(_root, "blobs");
    public string ThumbsDir => Path.Combine(_root, "thumbs");

    public string BlobPath(string sha) => Path.Combine(BlobsDir, sha[..2], sha[2..4], sha);

    public async Task<StagedFile> StageAsync(Stream input, long? maxBytes, CancellationToken ct)
    {
        string path = Path.Combine(TempDir, Guid.NewGuid().ToString("N") + ".part");
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long size = 0;
        try
        {
            await using FileStream fs = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            byte[] buffer = new byte[81920];
            int n;
            while ((n = await input.ReadAsync(buffer, ct)) > 0)
            {
                size += n;
                if (maxBytes is > 0 && size > maxBytes) throw new DomainException(ErrorCodes.PayloadTooLarge, "File is larger than the allowed upload size");
                hash.AppendData(buffer, 0, n);
                await fs.WriteAsync(buffer.AsMemory(0, n), ct);
            }
        }
        catch
        {
            TryDelete(path);
            throw;
        }
        return new StagedFile(path, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), size);
    }

    public void Commit(StagedFile file)
    {
        string dest = BlobPath(file.Sha256);
        if (File.Exists(dest)) { TryDelete(file.Path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Move(file.Path, dest);
    }

    public void Discard(StagedFile file) => TryDelete(file.Path);

    public Stream? OpenBlob(string sha256)
    {
        string p = BlobPath(sha256);
        return File.Exists(p) ? new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan) : null;
    }

    public string? ThumbPath(Guid attachmentId, int size)
    {
        foreach (string ext in new[] { "jpg", "png" })
        {
            string p = Path.Combine(ThumbsDir, $"{attachmentId:N}_{size}.{ext}");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public string NewThumbPath(Guid attachmentId, int size, string ext) => Path.Combine(ThumbsDir, $"{attachmentId:N}_{size}.{ext}");

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Removes blobs and thumbnails that no live or trashed attachment references anymore (S-7, Server API section 9.4).</summary>
public sealed class BlobGc(IStore store, FileStorage files, ILogger<BlobGc> log) : IBlobGc
{
    public async Task CollectAsync(CancellationToken ct = default)
    {
        // Runs inside a write transaction so that no upload can reference a blob while it is being removed.
        await store.WriteAsync(async tx =>
        {
            IReadOnlyList<Entity> attachments = await tx.ListAsync(EntityTypes.Attachment, null, true);
            HashSet<string?> shas = attachments.Select(a => a.Data.Str("sha256")).Where(s => s != null).ToHashSet()!;
            HashSet<string> ids = attachments.Select(a => a.Id.ToString("N")).ToHashSet();
            int removed = 0;
            if (Directory.Exists(files.BlobsDir))
                foreach (string f in Directory.EnumerateFiles(files.BlobsDir, "*", SearchOption.AllDirectories))
                    if (!shas.Contains(Path.GetFileName(f))) { Delete(f); removed++; }
            if (Directory.Exists(files.ThumbsDir))
                foreach (string f in Directory.EnumerateFiles(files.ThumbsDir))
                {
                    string id = Path.GetFileName(f).Split('_')[0];
                    if (!ids.Contains(id)) { Delete(f); removed++; }
                }
            if (Directory.Exists(files.TempDir))
                foreach (string f in Directory.EnumerateFiles(files.TempDir))
                    if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-24)) Delete(f);
            if (removed > 0) log.LogInformation("File clean-up removed {Count} unreferenced files", removed);
            return 0;
        }, ct);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class PgTokenStore(NpgsqlDataSource ds) : ITokenStore
{
    public async Task SaveAsync(string tokenHash, string fp, string? clientId, string? deviceName, CancellationToken ct)
    {
        await using NpgsqlCommand c = ds.CreateCommand("INSERT INTO tokens (token_hash, fingerprint, client_id, device_name) VALUES ($1,$2,$3,$4)");
        c.Parameters.Add(new NpgsqlParameter { Value = tokenHash });
        c.Parameters.Add(new NpgsqlParameter { Value = fp });
        c.Parameters.Add(new NpgsqlParameter { Value = (object?)clientId ?? DBNull.Value });
        c.Parameters.Add(new NpgsqlParameter { Value = (object?)deviceName ?? DBNull.Value });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> ExistsAsync(string tokenHash, string fp, CancellationToken ct)
    {
        await using NpgsqlCommand c = ds.CreateCommand("SELECT 1 FROM tokens WHERE token_hash = $1 AND fingerprint = $2");
        c.Parameters.Add(new NpgsqlParameter { Value = tokenHash });
        c.Parameters.Add(new NpgsqlParameter { Value = fp });
        return await c.ExecuteScalarAsync(ct) is not null;
    }

    public async Task DeleteAsync(string tokenHash, CancellationToken ct)
    {
        await using NpgsqlCommand c = ds.CreateCommand("DELETE FROM tokens WHERE token_hash = $1");
        c.Parameters.Add(new NpgsqlParameter { Value = tokenHash });
        await c.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteOutdatedAsync(string fp, CancellationToken ct)
    {
        await using NpgsqlCommand c = ds.CreateCommand("DELETE FROM tokens WHERE fingerprint <> $1");
        c.Parameters.Add(new NpgsqlParameter { Value = fp });
        await c.ExecuteNonQueryAsync(ct);
    }
}

public sealed class PgStatusProvider(NpgsqlDataSource ds, WsiOptions options) : IStatusProvider
{
    public async Task<StatusInfo> GetAsync(CancellationToken ct)
    {
        long items = 0, locations = 0, projects = 0, attachments = 0, files = 0;
        await using (NpgsqlCommand c = ds.CreateCommand(@"SELECT
            count(*) FILTER (WHERE entity_type='item'), count(*) FILTER (WHERE entity_type='location'),
            count(*) FILTER (WHERE entity_type='project'), count(*) FILTER (WHERE entity_type='attachment')
            FROM entities WHERE NOT deleted AND NOT purged"))
        await using (NpgsqlDataReader r = await c.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) { items = r.GetInt64(0); locations = r.GetInt64(1); projects = r.GetInt64(2); attachments = r.GetInt64(3); }
        await using (NpgsqlCommand c = ds.CreateCommand(@"SELECT COALESCE(SUM(size), 0)::bigint FROM (
            SELECT DISTINCT data->>'sha256' AS sha, (data->>'sizeBytes')::bigint AS size FROM entities
            WHERE entity_type='attachment' AND NOT purged AND data->>'sha256' IS NOT NULL) t"))
            files = (long)(await c.ExecuteScalarAsync(ct))!;
        DateTime? last = null;
        await using (NpgsqlCommand c = ds.CreateCommand("SELECT MAX(created_at) FROM backups"))
        {
            object? v = await c.ExecuteScalarAsync(ct);
            if (v is DateTime dt) last = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        }
        long free = 0;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(options.FilesDir))!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
        return new StatusInfo(items, locations, projects, attachments, files, free, last);
    }
}

public sealed class FileImportStore(WsiOptions options) : IImportStore
{
    private string Dir => Path.Combine(options.FilesDir, "imports");

    public async Task<Guid> SaveAsync(byte[] content, string fileName, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        Guid id = Guid.NewGuid();
        await File.WriteAllBytesAsync(Path.Combine(Dir, id + ".csv"), content, ct);
        return id;
    }

    public async Task<byte[]?> LoadAsync(Guid importId, CancellationToken ct)
    {
        string p = Path.Combine(Dir, importId + ".csv");
        return File.Exists(p) ? await File.ReadAllBytesAsync(p, ct) : null;
    }

    public void DeleteOlderThan(TimeSpan age)
    {
        if (!Directory.Exists(Dir)) return;
        foreach (string f in Directory.EnumerateFiles(Dir))
            if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow - age) File.Delete(f);
    }
}
