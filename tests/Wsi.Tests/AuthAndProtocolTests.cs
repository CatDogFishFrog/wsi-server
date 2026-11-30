using System.Net;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class AuthAndProtocolTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Health_meta_and_openapi_are_public()
    {
        Api anon = new(server.BaseUrl);
        Assert.Equal(HttpStatusCode.OK, (await anon.SendAsync(HttpMethod.Get, "/healthz")).Status);
        JsonNode meta = (await anon.SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        Assert.Equal("1.0.0", meta["contractVersion"]!.GetValue<string>());
        Assert.True(meta["authRequired"]!.GetValue<bool>());
        Assert.True(Guid.TryParse(meta["instanceId"]!.GetValue<string>(), out _));
        Assert.True(Guid.TryParse(meta["epoch"]!.GetValue<string>(), out _));
        JsonNode openapi = (await anon.SendAsync(HttpMethod.Get, "/openapi/v1.json")).Body!;
        Assert.NotNull(openapi["paths"]!["/api/v1/sync/push"]);
        Assert.NotNull(openapi["paths"]!["/api/v1/attachments/{id}/content"]);
    }

    [Fact]
    public async Task Meta_server_version_equals_the_build_version()
    {
        Api anon = new(server.BaseUrl);
        JsonNode meta = (await anon.SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        Assert.Equal(BuildVersion(), meta["serverVersion"]!.GetValue<string>());
    }

    /// <summary>Reads <c>&lt;Version&gt;</c> from Directory.Build.props, the single place where the version is set.</summary>
    private static string BuildVersion()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return XDocument.Load(Path.Combine(dir.FullName, "Directory.Build.props")).Descendants("Version").Single().Value;
    }

    [Fact]
    public async Task Protected_endpoints_need_a_valid_token()
    {
        Api anon = new(server.BaseUrl);
        ApiResponse r = await anon.SendAsync(HttpMethod.Get, "/api/v1/status");
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
        Assert.Equal("application/problem+json", r.Message.Content.Headers.ContentType!.MediaType);
        Assert.Equal("unauthorized", r.Body!["code"]!.GetValue<string>());
        anon.SetToken("nonsense");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
    }

    [Fact]
    public async Task Login_rejects_wrong_password_and_logout_revokes_the_token()
    {
        Api anon = new(server.BaseUrl);
        ApiResponse bad = await anon.SendAsync(HttpMethod.Post, "/api/v1/auth/login", JsonX.Parse("{\"password\":\"nope\"}"));
        Assert.Equal(HttpStatusCode.Unauthorized, bad.Status);
        Api api = await server.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Post, "/api/v1/auth/logout")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
    }

    [Fact]
    public async Task Incompatible_contract_major_version_gets_426()
    {
        Api api = await server.LoginAsync();
        ApiResponse r = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, req => { req.Headers.Remove("X-Contract-Version"); req.Headers.Add("X-Contract-Version", "2.0.0"); });
        Assert.Equal((HttpStatusCode)426, r.Status);
        Assert.Equal("contract_unsupported", r.Body!["code"]!.GetValue<string>());
        ApiResponse ok = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, req => { req.Headers.Remove("X-Contract-Version"); req.Headers.Add("X-Contract-Version", "1.7.3"); });
        Assert.Equal(HttpStatusCode.OK, ok.Status);
    }

    [Fact]
    public async Task Malformed_json_is_a_bad_request_problem()
    {
        Api api = await server.LoginAsync();
        ApiResponse r = await api.SendAsync(HttpMethod.Post, "/api/v1/sync/push", null, req =>
            req.Content = new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.Status);
        Assert.Equal("bad_request", r.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Json_responses_are_gzip_compressed_on_request_and_keep_utf8()
    {
        HttpClientHandler handler = new() { AutomaticDecompression = DecompressionMethods.None };
        using HttpClient http = new(handler) { BaseAddress = new Uri(server.BaseUrl) };
        HttpResponseMessage login = await new HttpClient().PostAsync(server.BaseUrl + "/api/v1/auth/login",
            new StringContent($"{{\"password\":\"{TestServer.Password}\"}}", System.Text.Encoding.UTF8, "application/json"),
            TestContext.Current.CancellationToken);
        string token = JsonNode.Parse(await login.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["token"]!.GetValue<string>();
        HttpRequestMessage req = new(HttpMethod.Get, "/api/v1/sync/changes?since=0&limit=50");
        req.Headers.Add("Authorization", "Bearer " + token);
        req.Headers.Add("Accept-Encoding", "gzip");
        HttpResponseMessage resp = await http.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Contains("gzip", string.Join(",", resp.Content.Headers.ContentEncoding));
    }

    [Fact]
    public async Task Responses_do_not_escape_cyrillic()
    {
        Api api = await server.LoginAsync();
        string raw = await api.Http.GetStringAsync("/api/v1/sync/changes?since=0&limit=3", TestContext.Current.CancellationToken);
        Assert.Contains("Опір", raw);
    }

    [Fact]
    public async Task Status_reports_counts_and_storage()
    {
        Api api = await server.LoginAsync();
        await api.NewLocationAsync("Статус-локація");
        JsonObject s = await api.GetOkAsync("/api/v1/status");
        Assert.True(s.Obj("counts")!.Long("locations")!.Value >= 1);
        Assert.True(s.Long("latestRev")!.Value > 0);
        Assert.True(s.Obj("storage")!.Long("freeBytes")!.Value > 0);
    }

    [Fact]
    public async Task Security_headers_are_set_and_unknown_routes_return_a_json_problem()
    {
        Api api = await server.LoginAsync();
        ApiResponse status = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, r => r.Headers.Add("Origin", "http://evil.example"));
        Assert.Equal("nosniff", string.Join(",", status.Message.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-store", status.Message.Headers.CacheControl!.ToString());
        Assert.False(status.Message.Headers.Contains("Access-Control-Allow-Origin"));
        ApiResponse missing = await api.SendAsync(HttpMethod.Get, "/api/v1/nothing-here");
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        Assert.Equal("not_found", missing.Body!["code"]!.GetValue<string>());
        Assert.DoesNotContain(" at Wsi.", missing.Body!.ToJsonString()); // no stack traces in error bodies
        Assert.NotNull(missing.Body!["traceId"]);
    }
}

public class RateLimitTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Five_failures_lock_logins_with_429_and_retry_after()
    {
        Api api = new(server.BaseUrl);
        for (int i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login", JsonX.Parse("{\"password\":\"x\"}"))).Status);
        ApiResponse r = await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login", JsonX.Parse($"{{\"password\":\"{TestServer.Password}\"}}"));
        Assert.Equal((HttpStatusCode)429, r.Status);
        Assert.Equal("rate_limited", r.Body!["code"]!.GetValue<string>());
        Assert.True(r.Message.Headers.Contains("Retry-After"));
    }
}

public class EpochTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task Epoch_is_stable_across_restarts_and_changes_when_the_file_copy_is_lost()
    {
        JsonNode first = (await new Api(server.BaseUrl).SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        await server.RestartAsync(false);
        JsonNode same = (await new Api(server.BaseUrl).SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        Assert.Equal(first["epoch"]!.GetValue<string>(), same["epoch"]!.GetValue<string>());
        Assert.Equal(first["instanceId"]!.GetValue<string>(), same["instanceId"]!.GetValue<string>());

        await server.RestartAsync(true);
        JsonNode changed = (await new Api(server.BaseUrl).SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        Assert.NotEqual(first["epoch"]!.GetValue<string>(), changed["epoch"]!.GetValue<string>());
        Assert.Equal(first["instanceId"]!.GetValue<string>(), changed["instanceId"]!.GetValue<string>());

        Api api = await server.LoginAsync();
        ApiResponse old = await api.SendAsync(HttpMethod.Get, $"/api/v1/sync/changes?since=0&epoch={first["epoch"]!.GetValue<string>()}");
        Assert.Equal(HttpStatusCode.Gone, old.Status);
        Assert.Equal("resync_required", old.Body!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_database_rolled_back_to_an_older_revision_gets_a_new_epoch()
    {
        Api api = await server.LoginAsync();
        await api.NewLocationAsync("Для водяного знака");
        long latest = (await api.GetOkAsync("/api/v1/status")).Long("latestRev")!.Value;
        string file = Path.Combine(server.FilesDir, "epoch");
        await Api.EventuallyAsync(() => Task.FromResult(File.Exists(file) && File.ReadAllLines(file).Length > 1 && long.Parse(File.ReadAllLines(file)[1]) >= latest),
            "watermark written");
        string before = (await new Api(server.BaseUrl).SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!["epoch"]!.GetValue<string>();
        // simulate: the file remembers revisions that the (restored) database no longer has
        string epoch = File.ReadAllLines(file)[0];
        await server.StopAppAsync();
        File.WriteAllText(file, epoch + "\n" + (latest + 1000) + "\n");
        await server.StartAppAsync();
        string after = (await new Api(server.BaseUrl).SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!["epoch"]!.GetValue<string>();
        Assert.NotEqual(before, after);
        Assert.Equal(after, File.ReadAllLines(file)[0]);
    }
}
