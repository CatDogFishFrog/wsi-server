using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wsi.Application;
using Wsi.Domain;
using Wsi.Infrastructure;
using Xunit;

namespace Wsi.Tests;

public class AttachmentTests(TestServer server) : IClassFixture<TestServer>
{
    private static byte[] Png(int w, int h, byte alpha = 255, byte seed = 0)
    {
        using Image<Rgba32> img = new(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) img[x, y] = new Rgba32((byte)(x + seed), (byte)y, 120, alpha);
        using MemoryStream ms = new();
        img.SaveAsPng(ms);
        return ms.ToArray();
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static Task<ApiResponse> Upload(Api api, Guid id, byte[] data, string ownerType, Guid owner, string name = "фото.png",
        string mime = "image/png", string? sha = "auto") =>
        api.SendAsync(HttpMethod.Put, $"/api/v1/attachments/{id}", null, req =>
        {
            req.Content = new ByteArrayContent(data);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue(mime);
            req.Headers.Add("X-Owner-Type", ownerType);
            req.Headers.Add("X-Owner-Id", owner.ToString());
            req.Headers.Add("X-File-Name", Uri.EscapeDataString(name));
            if (sha is not null) req.Headers.Add("X-Content-SHA256", sha == "auto" ? Sha(data) : sha);
        });

    [Fact]
    public async Task Upload_creates_the_attachment_with_server_fields_and_main_flag()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("З фото");
        byte[] data = Png(40, 30);
        Guid id = Guid.NewGuid();
        ApiResponse r = await Upload(api, id, data, "item", item);
        Assert.Equal(HttpStatusCode.Created, r.Status);
        Assert.Equal(id.ToString(), r.Body!["id"]!.GetValue<string>());
        JsonObject e = (await api.EntityAsync("attachment", id))!;
        Assert.Equal("фото.png", e.Str("fileName"));
        Assert.Equal("image/png", e.Str("mimeType"));
        Assert.Equal(data.Length, e.Long("sizeBytes"));
        Assert.Equal(Sha(data), e.Str("sha256"));
        Assert.True(e.Bool("isMain"));
        Assert.Equal(0, e.Long("sortOrder"));
        Assert.Equal("item", e.Str("ownerType"));

        Guid second = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await Upload(api, second, Png(10, 10, seed: 9), "item", item)).Status);
        JsonObject e2 = (await api.EntityAsync("attachment", second))!;
        Assert.False(e2.Bool("isMain"));
        Assert.Equal(1, e2.Long("sortOrder"));

        await api.UpdateOkAsync("attachment", second, JsonX.Parse("{\"isMain\":true}"));
        Assert.False((await api.EntityAsync("attachment", id))!.Bool("isMain"));
        Assert.True((await api.EntityAsync("attachment", second))!.Bool("isMain"));
    }

    [Fact]
    public async Task Upload_is_idempotent_and_conflicts_on_different_content()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Ідемпотентні вкладення");
        byte[] data = Png(20, 20);
        Guid id = Guid.NewGuid();
        ApiResponse first = await Upload(api, id, data, "item", item);
        ApiResponse again = await Upload(api, id, data, "item", item);
        Assert.Equal(HttpStatusCode.OK, again.Status);
        Assert.Equal(first.Body!["rev"]!.GetValue<long>(), again.Body!["rev"]!.GetValue<long>());
        ApiResponse other = await Upload(api, id, Png(20, 20, seed: 50), "item", item);
        Assert.Equal(HttpStatusCode.Conflict, other.Status);
        Assert.Equal("conflict", other.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Bad_uploads_are_rejected_without_side_effects()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Погані вкладення");
        byte[] data = Png(8, 8);
        Guid id = Guid.NewGuid();
        ApiResponse mismatch = await Upload(api, id, data, "item", item, sha: new string('0', 64));
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.Status);
        Assert.Equal("checksum_mismatch", mismatch.Body!["code"]!.GetValue<string>());
        Assert.Null(await api.EntityAsync("attachment", id));
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(api, Guid.NewGuid(), data, "item", Guid.NewGuid())).Status);
        ApiResponse badType = await Upload(api, Guid.NewGuid(), data, "spaceship", item);
        Assert.Equal(HttpStatusCode.BadRequest, badType.Status);
        Assert.Equal("validation_failed", badType.Body!["code"]!.GetValue<string>());
        JsonObject upsert = await api.OneAsync(Api.Upsert("attachment", Guid.NewGuid(), JsonX.Parse($"{{\"ownerType\":\"item\",\"ownerId\":\"{item}\",\"fileName\":\"x\"}}")));
        Assert.Equal("rejected", upsert.Str("status")); // attachments are created by upload only
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(server.FilesDir, "tmp")));
    }

    [Fact]
    public async Task Content_is_served_with_etag_disposition_and_ranges()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Завантаження");
        byte[] data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0123456789", 100)));
        Guid id = Guid.NewGuid();
        await Upload(api, id, data, "item", item, "Опис товару.txt", "text/plain");
        HttpResponseMessage r = await api.Http.GetAsync($"/api/v1/attachments/{id}/content", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(data, await r.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Equal("sandbox; default-src 'none'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("max-age=31536000, private, immutable", r.Headers.CacheControl!.ToString());
        Assert.Equal($"\"{Sha(data)}\"", r.Headers.ETag!.Tag);
        Assert.Contains("filename*=UTF-8''", r.Content.Headers.ContentDisposition!.ToString());
        Assert.Equal("text/plain", r.Content.Headers.ContentType!.MediaType);
        HttpRequestMessage req = new(HttpMethod.Get, $"/api/v1/attachments/{id}/content");
        req.Headers.Range = new RangeHeaderValue(0, 9);
        HttpResponseMessage part = await api.Http.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal("0123456789", await part.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"/api/v1/attachments/{Guid.NewGuid()}/content", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Thumbnails_are_generated_without_upscaling_and_keep_transparency()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Мініатюри");
        Guid big = Guid.NewGuid();
        await Upload(api, big, Png(600, 400), "item", item);
        await Api.EventuallyAsync(async () => (await api.EntityAsync("attachment", big))!.Bool("hasThumbnail"), "thumbnail generated");
        JsonObject e = (await api.EntityAsync("attachment", big))!;
        Assert.Equal(600, e.Long("width"));
        Assert.Equal(400, e.Long("height"));

        HttpResponseMessage t256 = await api.Http.GetAsync($"/api/v1/attachments/{big}/thumb?size=256", TestContext.Current.CancellationToken);
        Assert.Equal("image/jpeg", t256.Content.Headers.ContentType!.MediaType);
        Assert.Equal("sandbox; default-src 'none'", t256.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", t256.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("max-age=31536000, private, immutable", t256.Headers.CacheControl!.ToString());
        Assert.Equal($"\"{e.Str("sha256")}-256\"", t256.Headers.ETag!.Tag);
        ImageInfo i256 = Image.Identify(await t256.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.Equal(256, Math.Max(i256.Width, i256.Height));
        Assert.Equal(171, i256.Height); // aspect ratio kept: 600x400 -> 256x171
        ImageInfo t1024 = Image.Identify(await api.Http.GetByteArrayAsync($"/api/v1/attachments/{big}/thumb?size=1024", TestContext.Current.CancellationToken));
        Assert.Equal(600, t1024.Width); // never enlarged
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Http.GetAsync($"/api/v1/attachments/{big}/thumb?size=300", TestContext.Current.CancellationToken)).StatusCode);

        Guid alpha = Guid.NewGuid();
        await Upload(api, alpha, Png(50, 50, alpha: 100, seed: 3), "item", item);
        await Api.EventuallyAsync(async () => (await api.EntityAsync("attachment", alpha))!.Bool("hasThumbnail"), "alpha thumbnail");
        HttpResponseMessage ta = await api.Http.GetAsync($"/api/v1/attachments/{alpha}/thumb?size=256", TestContext.Current.CancellationToken);
        Assert.Equal("image/png", ta.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Non_images_get_no_thumbnail()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Документ");
        Guid id = Guid.NewGuid();
        await Upload(api, id, Encoding.UTF8.GetBytes("просто текст"), "item", item, "нотатки.txt", "text/plain");
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Assert.False((await api.EntityAsync("attachment", id))!.Bool("hasThumbnail"));
        ApiResponse r = await api.SendAsync(HttpMethod.Get, $"/api/v1/attachments/{id}/thumb?size=256");
        Assert.Equal(HttpStatusCode.NotFound, r.Status);
        Assert.Equal("thumbnail_not_available", r.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Deleting_the_owner_hides_files_and_purge_removes_unreferenced_blobs_only()
    {
        Api api = await server.LoginAsync();
        Guid a = await api.NewItemAsync("Власник A");
        Guid b = await api.NewItemAsync("Власник B");
        byte[] shared = Encoding.UTF8.GetBytes("спільний вміст " + Guid.NewGuid());
        byte[] unique = Encoding.UTF8.GetBytes("унікальний вміст " + Guid.NewGuid());
        Guid att1 = Guid.NewGuid();
        Guid att2 = Guid.NewGuid();
        Guid att3 = Guid.NewGuid();
        await Upload(api, att1, shared, "item", a, "a.txt", "text/plain");
        await Upload(api, att2, shared, "item", b, "b.txt", "text/plain");
        await Upload(api, att3, unique, "item", a, "c.txt", "text/plain");
        string BlobPath(byte[] d) { string s = Sha(d); return Path.Combine(server.FilesDir, "blobs", s[..2], s[2..4], s); }
        Assert.True(File.Exists(BlobPath(shared)));

        await api.AppliedAsync(Api.Delete("item", a));
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"/api/v1/attachments/{att1}/content", TestContext.Current.CancellationToken)).StatusCode);
        Assert.True((await api.ChangeAsync("attachment", att3))!.Bool("deleted"));
        await api.AppliedAsync(Api.Restore("item", a));
        Assert.Equal(HttpStatusCode.OK, (await api.Http.GetAsync($"/api/v1/attachments/{att1}/content", TestContext.Current.CancellationToken)).StatusCode);

        await api.AppliedAsync(Api.Delete("item", a));
        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/trash/item/{a}")).Status);
        Assert.True(File.Exists(BlobPath(shared)), "blob still referenced by the other owner");
        Assert.False(File.Exists(BlobPath(unique)), "unreferenced blob must be removed");
        Assert.Equal(HttpStatusCode.OK, (await api.Http.GetAsync($"/api/v1/attachments/{att2}/content", TestContext.Current.CancellationToken)).StatusCode);

        await api.AppliedAsync(Api.Delete("item", b));
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/trash/item/{b}");
        Assert.False(File.Exists(BlobPath(shared)));
    }

    [Fact]
    public async Task Uploading_to_a_deleted_owner_is_rejected()
    {
        Api api = await server.LoginAsync();
        Guid item = await api.NewItemAsync("Видалений власник");
        await api.AppliedAsync(Api.Delete("item", item));
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(api, Guid.NewGuid(), Png(5, 5), "item", item)).Status);
    }

    [Fact]
    public async Task Attachments_can_belong_to_locations_projects_and_instances()
    {
        Api api = await server.LoginAsync();
        Guid loc = await api.NewLocationAsync("Фото місця");
        Guid proj = await api.NewProjectAsync("Фото проєкту");
        Assert.Equal(HttpStatusCode.Created, (await Upload(api, Guid.NewGuid(), Png(9, 9), "location", loc)).Status);
        Assert.Equal(HttpStatusCode.Created, (await Upload(api, Guid.NewGuid(), Png(9, 9), "project", proj)).Status);
    }
}

public class FileStorageTests
{
    [Fact]
    public async Task Staging_enforces_the_upload_limit_and_cleans_up()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wsi-fs-" + Guid.NewGuid().ToString("N"));
        try
        {
            FileStorage fs = new(new WsiOptions { FilesDir = dir, ServerVersion = "test", ServerApiVersion = "test" });
            using MemoryStream big = new(new byte[5000]);
            DomainException ex = await Assert.ThrowsAsync<DomainException>(() => fs.StageAsync(big, 1000, CancellationToken.None));
            Assert.Equal(ErrorCodes.PayloadTooLarge, ex.Code);
            Assert.Empty(Directory.EnumerateFiles(fs.TempDir));
            using MemoryStream ok = new(Encoding.UTF8.GetBytes("abc"));
            StagedFile staged = await fs.StageAsync(ok, 1000, CancellationToken.None);
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", staged.Sha256);
            fs.Commit(staged);
            Assert.NotNull(fs.OpenBlob(staged.Sha256));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
