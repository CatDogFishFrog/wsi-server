using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Net.Http.Headers;
using Npgsql;
using Wsi.Application;
using Wsi.Application.Search;
using Wsi.Domain;
using Wsi.Infrastructure;

namespace Wsi.Api;

public static class Endpoints
{
    private const string V1 = "/api/v1";

    private static IResult J(JsonNode body, int status = 200) =>
        Results.Text(body.ToJson(), "application/json; charset=utf-8", null, status);

    private static async Task<JsonObject> BodyAsync(HttpRequest r, CancellationToken ct)
    {
        JsonNode? n;
        try { n = await JsonNode.ParseAsync(r.Body, cancellationToken: ct); }
        catch (System.Text.Json.JsonException ex) { throw new DomainException(ErrorCodes.BadRequest, "Invalid JSON: " + ex.Message); }
        return n as JsonObject ?? throw new DomainException(ErrorCodes.BadRequest, "A JSON object is required in the request body");
    }

    private static string? H(HttpContext c, string name)
    {
        string v = c.Request.Headers[name].ToString();
        return v.Length == 0 ? null : v;
    }

    private static int IntParam(HttpContext c, string name, int def, int min = int.MinValue, int max = int.MaxValue)
    {
        string s = c.Request.Query[name].ToString();
        if (s.Length == 0) return def;
        if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < min || v > max)
            throw new DomainException(ErrorCodes.BadRequest, $"Query parameter {name} is invalid");
        return v;
    }

    private static Guid? GuidParam(HttpContext c, string name)
    {
        string s = c.Request.Query[name].ToString();
        if (s.Length == 0) return null;
        return Guid.TryParse(s, out Guid g) ? g : throw new DomainException(ErrorCodes.BadRequest, $"Query parameter {name} is not a UUID");
    }

    private static RouteHandlerBuilder Op(this RouteHandlerBuilder b, string summary) => b.WithSummary(summary);

    public static void Map(WebApplication app)
    {
        app.MapGet("/healthz", async (HttpContext ctx, NpgsqlDataSource ds, CancellationToken ct) =>
        {
            try
            {
                await using NpgsqlCommand c = ds.CreateCommand("SELECT 1");
                await c.ExecuteScalarAsync(ct);
                await ctx.Response.WriteAsJsonAsync(new { status = "ok" }, ct);
            }
            catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or IOException)
            {
                await Problem.WriteAsync(ctx, 503, ErrorCodes.ServiceUnavailable, "Database is unavailable", null);
            }
        }).AllowAnonymous().Op("Liveness and database check");

        app.MapGet(V1 + "/meta", (SyncService sync) => J(sync.Meta())).AllowAnonymous().Op("Server metadata");

        app.MapPost(V1 + "/auth/login", async (HttpContext ctx, IAuthenticator auth, CancellationToken ct) =>
        {
            JsonObject body = await BodyAsync(ctx.Request, ct);
            ActorContext actor = ApiActor.Of(ctx);
            string token = await auth.LoginAsync(body.Str("password"), ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                actor.ClientId, actor.DeviceName, ct);
            return J(new JsonObject { ["token"] = token, ["tokenType"] = "Bearer" });
        }).AllowAnonymous().Op("Log in with the shared password");

        app.MapPost(V1 + "/auth/logout", async (HttpContext ctx, IAuthenticator auth, CancellationToken ct) =>
        {
            await auth.LogoutAsync((string)ctx.Items["token"]!, ct);
            return Results.NoContent();
        }).Op("Revoke the current token");

        app.MapGet(V1 + "/status", async (SyncService sync, IStatusProvider status, CancellationToken ct) =>
            J(await sync.StatusAsync(status, ct))).Op("Counts, storage and backup status");

        // --- sync ---
        app.MapGet(V1 + "/sync/changes", async (HttpContext ctx, SyncService sync, CancellationToken ct) =>
        {
            long since = 0L;
            string s = ctx.Request.Query["since"].ToString();
            if (s.Length > 0 && !long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out since))
                throw new DomainException(ErrorCodes.BadRequest, "since must be an integer");
            int? limit = ctx.Request.Query.ContainsKey("limit") ? IntParam(ctx, "limit", 500, 1) : null;
            return J(await sync.ChangesAsync(since, limit, GuidParam(ctx, "epoch"), GuidParam(ctx, "instanceId"), ct));
        }).Op("Pull changes since a revision");

        app.MapPost(V1 + "/sync/push", async (HttpContext ctx, PushService push, CancellationToken ct) =>
            J(await push.PushAsync(await BodyAsync(ctx.Request, ct), ApiActor.Of(ctx), ct))).Op("Push a batch of mutations");

        app.MapGet(V1 + "/sync/stream", async (HttpContext ctx, SseHub hub, CancellationToken ct) =>
        {
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            (ChannelReader<long> reader, IDisposable sub) = hub.Subscribe();
            using (sub)
            {
                await ctx.Response.WriteAsync(": connected\n\n", ct);
                await ctx.Response.Body.FlushAsync(ct);
                while (!ct.IsCancellationRequested)
                {
                    using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    try
                    {
                        long latest = await reader.ReadAsync(timeout.Token);
                        await ctx.Response.WriteAsync($"event: rev\ndata: {{\"latestRev\":{latest},\"epoch\":\"{hub.Epoch}\"}}\n\n", ct);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        await ctx.Response.WriteAsync(": ping\n\n", ct);
                    }
                    await ctx.Response.Body.FlushAsync(ct);
                }
            }
        }).Op("Server-sent events with the latest revision");

        // --- search ---
        app.MapPost(V1 + "/search/items", async (HttpContext ctx, SearchService search, CancellationToken ct) =>
        {
            JsonObject body = await BodyAsync(ctx.Request, ct);
            (ItemQuery query, Dictionary<string, string> errors) = ItemQuery.Parse(body.Obj("query"));
            if (errors.Count > 0)
            {
                JsonObject fe = new();
                foreach (KeyValuePair<string, string> kv in errors) fe[$"query.{kv.Key}"] = kv.Value;
                throw new DomainException(ErrorCodes.ValidationFailed, "Invalid query", new JsonObject { ["fieldErrors"] = fe });
            }
            int limit = body["limit"].IsNull() ? 50 : (int)(body.Long("limit") ?? -1);
            int offset = body["offset"].IsNull() ? 0 : (int)(body.Long("offset") ?? -1);
            if (limit < 1 || limit > 500 || offset < 0) throw new DomainException(ErrorCodes.BadRequest, "limit must be 1..500 and offset >= 0");
            (int total, List<Hit> hits) = search.SearchItems(query, limit, offset);
            JsonArray arr = new();
            foreach (Hit h in hits) arr.Add(new JsonObject { ["itemId"] = Fmt.G(h.Id), ["score"] = h.Score });
            return J(new JsonObject { ["total"] = total, ["hits"] = arr });
        }).Op("Search items with filters");

        app.MapGet(V1 + "/search/global", (HttpContext ctx, SearchService search) =>
        {
            int limit = IntParam(ctx, "limit", 20, 1, 100);
            (List<Hit> items, List<Hit> locs, List<Hit> projs, (string Kind, Guid Id)? code) = search.Global(ctx.Request.Query["q"].ToString(), limit);
            JsonArray Hits(IEnumerable<Hit> h)
            {
                JsonArray a = new();
                foreach (Hit x in h) a.Add(new JsonObject { ["id"] = Fmt.G(x.Id), ["score"] = x.Score });
                return a;
            }
            return J(new JsonObject
            {
                ["items"] = Hits(items), ["locations"] = Hits(locs), ["projects"] = Hits(projs),
                ["codeMatch"] = code is { } c ? new JsonObject { ["kind"] = c.Kind, ["id"] = Fmt.G(c.Id) } : null,
            });
        }).Op("Search items, locations and projects; recognises QR/short codes");

        // --- attachments ---
        app.MapPut(V1 + "/attachments/{id:guid}", async (Guid id, HttpContext ctx, AttachmentService svc, CancellationToken ct) =>
        {
            ctx.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = null;
            AttachmentService.UploadHeaders headers = new(H(ctx, "Content-Type"), H(ctx, "X-Owner-Type"), H(ctx, "X-Owner-Id"),
                H(ctx, "X-File-Name"), H(ctx, "X-Content-SHA256"));
            (int status, JsonObject body) = await svc.UploadAsync(id, headers, ctx.Request.Body, ApiActor.Of(ctx), ct);
            return J(body, status);
        }).Op("Upload an attachment (raw body)");

        app.MapGet(V1 + "/attachments/{id:guid}/content", async (Guid id, HttpContext ctx, IStore store, IFileStorage files) =>
        {
            Entity? e = await store.ReadAsync(tx => tx.GetAsync(EntityTypes.Attachment, id), ctx.RequestAborted);
            if (e is null || !e.Live) throw new DomainException(ErrorCodes.NotFound, "Attachment was not found");
            string sha = e.Data.Str("sha256")!;
            Stream stream = files.OpenBlob(sha) ?? throw new DomainException(ErrorCodes.NotFound, "Attachment content is missing");
            string name = e.Data.Str("fileName") ?? "file";
            string ascii = new(name.Select(ch => ch is >= ' ' and < '\u007f' and not '"' and not '\\' ? ch : '_').ToArray());
            ctx.Response.Headers.ContentDisposition = $"inline; filename=\"{ascii}\"; filename*=UTF-8''{Uri.EscapeDataString(name)}";
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            ctx.Response.Headers["Content-Security-Policy"] = "sandbox; default-src 'none'";
            return Results.File(stream, e.Data.Str("mimeType") ?? "application/octet-stream", null, null,
                new EntityTagHeaderValue($"\"{sha}\""), true);
        }).Op("Download the original file (supports Range)");

        app.MapGet(V1 + "/attachments/{id:guid}/thumb", async (Guid id, HttpContext ctx, IStore store, IFileStorage files) =>
        {
            int size = IntParam(ctx, "size", 256);
            if (size is not (256 or 1024)) throw new DomainException(ErrorCodes.BadRequest, "size must be 256 or 1024");
            Entity? e = await store.ReadAsync(tx => tx.GetAsync(EntityTypes.Attachment, id), ctx.RequestAborted);
            if (e is null || !e.Live) throw new DomainException(ErrorCodes.NotFound, "Attachment was not found");
            string? path = e.Data.Bool("hasThumbnail") ? files.ThumbPath(id, size) : null;
            if (path is null) throw new DomainException(ErrorCodes.ThumbnailNotAvailable, "No thumbnail is available");
            ctx.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            ctx.Response.Headers["Content-Security-Policy"] = "sandbox; default-src 'none'";
            return Results.File(path, path.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg", null, null,
                new EntityTagHeaderValue($"\"{e.Data.Str("sha256")}-{size}\""), true);
        }).Op("Download a thumbnail (size=256|1024)");

        // --- history & trash ---
        app.MapGet(V1 + "/history", async (HttpContext ctx, HistoryService history) =>
            J(await history.ListAsync(ctx.Request.Query["entityType"].ToString() is { Length: > 0 } t ? t : null, GuidParam(ctx, "entityId"),
                IntParam(ctx, "limit", 50, 1), ctx.Request.Query["before"].ToString() is { Length: > 0 } b ? b : null, ctx.RequestAborted)))
            .Op("Change history of one entity");

        app.MapGet(V1 + "/trash", async (HttpContext ctx, TrashService trash) =>
            J(await trash.ListAsync(ctx.Request.Query["entityType"].ToString() is { Length: > 0 } t ? t : null, IntParam(ctx, "limit", 50, 1),
                ctx.Request.Query["cursor"].ToString() is { Length: > 0 } c ? c : null, ctx.RequestAborted))).Op("List the trash");

        app.MapDelete(V1 + "/trash/{entityType}/{id:guid}", async (string entityType, Guid id, TrashService trash, CancellationToken ct) =>
        {
            await trash.PurgeAsync(entityType, id, ct);
            return Results.NoContent();
        }).Op("Permanently delete a trash entry");

        // --- jobs, import, export, backups ---
        app.MapGet(V1 + "/jobs/{id:guid}", async (Guid id, IJobQueue jobs, CancellationToken ct) =>
        {
            JobInfo j = await jobs.GetAsync(id, ct) ?? throw new DomainException(ErrorCodes.NotFound, "Job was not found");
            return J(new JsonObject
            {
                ["id"] = Fmt.G(j.Id), ["kind"] = j.Kind, ["status"] = j.Status,
                ["progress"] = new JsonObject { ["done"] = j.Done, ["total"] = j.Total }, ["result"] = j.Result, ["error"] = j.Error,
            });
        }).Op("Background job status");

        app.MapPost(V1 + "/imports", async (HttpContext ctx, ImportService import, CancellationToken ct) =>
        {
            string? name = H(ctx, "X-File-Name");
            try { name = name is null ? null : Uri.UnescapeDataString(name); } catch (UriFormatException) { }
            return J(await import.UploadAsync(ctx.Request.Body, name, ct));
        }).Op("Upload a CSV file for import and get a preview");

        app.MapPost(V1 + "/imports/{id:guid}/commit", async (Guid id, HttpContext ctx, ImportService import, CancellationToken ct) =>
        {
            Guid jobId = await import.CommitAsync(id, await BodyAsync(ctx.Request, ct), ct);
            return J(new JsonObject { ["jobId"] = Fmt.G(jobId) }, 202);
        }).Op("Start the import with a column mapping");

        app.MapGet(V1 + "/export/items.csv", async (HttpContext ctx, ExportService export) =>
        {
            ctx.Response.ContentType = "text/csv; charset=utf-8";
            ctx.Response.Headers.ContentDisposition = "attachment; filename=\"items.csv\"";
            await export.WriteItemsCsvAsync(ctx.Response.Body, ctx.RequestAborted);
        }).Op("Export items as CSV");

        app.MapGet(V1 + "/export/snapshot.json", async (HttpContext ctx, ExportService export) =>
        {
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.Headers.ContentDisposition = "attachment; filename=\"snapshot.json\"";
            await export.WriteSnapshotAsync(ctx.Response.Body, ctx.RequestAborted);
        }).Op("Export all entities as JSON");

        app.MapGet(V1 + "/backups", async (PgBackupCatalog catalog, CancellationToken ct) =>
            J(new JsonObject { ["backups"] = await catalog.ListAsync(ct) })).Op("List database backups");

        app.MapPost(V1 + "/backups", async (IJobQueue jobs, CancellationToken ct) =>
        {
            Guid id = await jobs.EnqueueAsync("backup", new JsonObject { ["kind"] = "manual" }, ct);
            return J(new JsonObject { ["jobId"] = Fmt.G(id) }, 202);
        }).Op("Start a manual backup");

        app.MapPost(V1 + "/labels/pdf", async (HttpContext ctx, LabelService labels, CancellationToken ct) =>
            Results.File(await labels.RenderAsync(await BodyAsync(ctx.Request, ct), ct), "application/pdf")).Op("Render QR labels as PDF");

        app.MapGet("/openapi/v1.json", (EndpointDataSource source) => J(OpenApi.Build(source))).Op("OpenAPI document generated from the endpoints");
    }
}

/// <summary>OpenAPI 3 document generated from the registered routes.</summary>
public static class OpenApi
{
    private static readonly HashSet<string> PublicPaths = ["/healthz", "/api/v1/meta", "/api/v1/auth/login", "/openapi/v1.json"];

    public static JsonObject Build(EndpointDataSource source)
    {
        JsonObject paths = new();
        foreach (RouteEndpoint ep in source.Endpoints.OfType<RouteEndpoint>().OrderBy(e => e.RoutePattern.RawText, StringComparer.Ordinal))
        {
            string raw = ep.RoutePattern.RawText ?? "";
            string path = System.Text.RegularExpressions.Regex.Replace(raw, @"\{(\w+)(:[^}]*)?\}", "{$1}");
            IReadOnlyList<string> methods = ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            string? summary = ep.Metadata.GetMetadata<Microsoft.AspNetCore.Http.Metadata.IEndpointSummaryMetadata>()?.Summary;
            if (paths[path] is not JsonObject item) paths[path] = item = new JsonObject();
            foreach (string m in methods)
            {
                JsonArray parameters = new();
                foreach (RoutePatternParameterPart seg in ep.RoutePattern.Parameters)
                    parameters.Add(new JsonObject
                    {
                        ["name"] = seg.Name, ["in"] = "path", ["required"] = true,
                        ["schema"] = new JsonObject { ["type"] = "string" },
                    });
                JsonObject op = new()
                {
                    ["summary"] = summary, ["parameters"] = parameters,
                    ["responses"] = new JsonObject
                    {
                        ["200"] = new JsonObject { ["description"] = "Success" },
                        ["default"] = new JsonObject
                        {
                            ["description"] = "Error (application/problem+json, see Server API section 2.11)",
                        },
                    },
                };
                if (!PublicPaths.Contains(raw)) op["security"] = new JsonArray(new JsonObject { ["bearerAuth"] = new JsonArray() });
                item[m.ToLowerInvariant()] = op;
            }
        }
        return new JsonObject
        {
            ["openapi"] = "3.0.3",
            ["info"] = new JsonObject
            {
                ["title"] = "Workshop Inventory Server API", ["version"] = WsiHost.ServerApiVersion,
                ["description"] = "Generated from the routes. Request and response shapes are defined by the Server API (docs/CONTRACT-CHANGES.md until docs/API-CONTRACT.md exists).",
            },
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject { ["bearerAuth"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer" } },
            },
        };
    }
}
