using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wsi.Domain;

namespace Wsi.Application;

/// <summary>Attachment upload (Server API section 9.1): idempotent, content-addressed, owner-checked.</summary>
public sealed partial class AttachmentService(IStore store, IFileStorage files, EntityWriter writer, RulesRegistry rules, WsiOptions options)
{
    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha();

    public sealed record UploadHeaders(string? ContentType, string? OwnerType, string? OwnerId, string? FileName, string? Sha256);

    public async Task<(int Status, JsonObject Body)> UploadAsync(Guid id, UploadHeaders h, Stream body, ActorContext actor, CancellationToken ct)
    {
        Dictionary<string, string> errors = new();
        if (h.OwnerType is null || !Enums.OwnerTypes.Contains(h.OwnerType)) errors["X-Owner-Type"] = "invalid_value";
        if (!Guid.TryParse(h.OwnerId, out Guid ownerId)) errors["X-Owner-Id"] = "invalid_uuid";
        string? fileName = null;
        if (string.IsNullOrWhiteSpace(h.FileName)) errors["X-File-Name"] = "required";
        else
        {
            try { fileName = Uri.UnescapeDataString(h.FileName).Trim(); }
            catch (UriFormatException) { errors["X-File-Name"] = "invalid_encoding"; }
            if (fileName is { Length: 0 or > 200 }) errors["X-File-Name"] = "length_1_to_200";
        }
        if (h.Sha256 is not null && !Sha().IsMatch(h.Sha256)) errors["X-Content-SHA256"] = "invalid_hex";
        if (errors.Count > 0)
        {
            JsonObject fe = new();
            foreach (KeyValuePair<string, string> kv in errors) fe[kv.Key] = kv.Value;
            throw new DomainException(ErrorCodes.ValidationFailed, "Invalid upload headers", new JsonObject { ["fieldErrors"] = fe });
        }
        string mime = (h.ContentType ?? "application/octet-stream").Split(';')[0].Trim().ToLowerInvariant();
        if (mime.Length is 0 or > 200) mime = "application/octet-stream";
        string ownerType = EntityTypes.IsKnown(h.OwnerType!) ? h.OwnerType! : "";

        Entity? owner = await store.ReadAsync(tx => tx.GetAsync(ownerType, ownerId), ct);
        if (owner is null || !owner.Live)
            throw new DomainException(ErrorCodes.ReferenceNotFound, $"Owner {h.OwnerType} {ownerId} does not exist");

        StagedFile staged = await files.StageAsync(body, options.MaxUploadBytes > 0 ? options.MaxUploadBytes : null, ct);
        try
        {
            if (h.Sha256 is not null && !string.Equals(h.Sha256, staged.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new DomainException(ErrorCodes.ChecksumMismatch, "SHA-256 of the received body differs from X-Content-SHA256");
            return await store.WriteAsync(async tx =>
            {
                Entity? existing = await tx.GetAsync(EntityTypes.Attachment, id);
                if (existing is not null)
                {
                    if (!existing.Purged && existing.Data.Str("sha256") == staged.Sha256)
                    {
                        files.Discard(staged);
                        return (200, new JsonObject { ["id"] = Fmt.G(id), ["rev"] = existing.Rev });
                    }
                    throw new DomainException(ErrorCodes.Conflict, "An attachment with this id and different content already exists",
                        new JsonObject { ["reason"] = "different_content" });
                }
                Entity? o = await tx.GetAsync(ownerType, ownerId);
                if (o is null || !o.Live) throw new DomainException(ErrorCodes.ReferenceNotFound, $"Owner {ownerType} {ownerId} does not exist");

                files.Commit(staged);
                IReadOnlyList<Entity> siblings = await tx.ListAsync(EntityTypes.Attachment, new EntityFilter("ownerId", FilterOp.Eq, Fmt.G(ownerId)));
                bool isImage = mime.StartsWith("image/", StringComparison.Ordinal);
                bool hasImage = siblings.Any(s => s.Data.Str("mimeType")?.StartsWith("image/", StringComparison.Ordinal) == true);
                JsonObject data = new();
                SchemaValidator.ApplyDefaults(Schemas.Get(EntityTypes.Attachment), data);
                data["ownerType"] = ownerType;
                data["ownerId"] = Fmt.G(ownerId);
                data["fileName"] = fileName;
                data["mimeType"] = mime;
                data["sizeBytes"] = staged.Size;
                data["sha256"] = staged.Sha256;
                data["isMain"] = isImage && !hasImage;
                data["sortOrder"] = siblings.Count == 0 ? 0 : siblings.Max(s => s.Data.Long("sortOrder") ?? 0) + 1;
                OpContext ctx = new() { Tx = tx, Actor = actor, OccurredAt = tx.Now, Writer = writer, Rules = rules };
                Entity e = await writer.CreateAsync(ctx, EntityTypes.Attachment, id, data);
                return (201, new JsonObject { ["id"] = Fmt.G(id), ["rev"] = e.Rev });
            }, ct);
        }
        catch
        {
            files.Discard(staged);
            throw;
        }
    }
}
