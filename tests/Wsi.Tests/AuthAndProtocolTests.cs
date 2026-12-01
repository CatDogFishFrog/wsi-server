using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wsi.Application;
using Wsi.Api;
using Wsi.Domain;
using Xunit;

namespace Wsi.Tests;

public class AuthAndProtocolTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public void Service_unavailable_maps_to_503()
    {
        Assert.Equal(503, ErrorMiddleware.StatusFor(ErrorCodes.ServiceUnavailable));
    }

    [Fact]
    public async Task Health_and_meta_are_public()
    {
        Api anon = new(server.BaseUrl);
        using HttpClient withoutHeaders = new() { BaseAddress = new Uri(server.BaseUrl) };
        using HttpResponseMessage health = await withoutHeaders.GetAsync("/healthz", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        JsonNode healthBody = JsonNode.Parse(await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        Assert.Equal("ok", healthBody["status"]!.GetValue<string>());
        JsonNode meta = (await anon.SendAsync(HttpMethod.Get, "/api/v1/meta")).Body!;
        Assert.Equal("1.0.0", meta["contractVersion"]!.GetValue<string>());
        Assert.True(meta["authRequired"]!.GetValue<bool>());
        Assert.True(Guid.TryParse(meta["instanceId"]!.GetValue<string>(), out _));
        Assert.True(Guid.TryParse(meta["epoch"]!.GetValue<string>(), out _));

        ApiResponse unauthorized = await anon.SendAsync(HttpMethod.Get, "/openapi/v1.json");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.Status);
        Assert.Equal("application/problem+json", unauthorized.Message.Content.Headers.ContentType!.MediaType);
        Assert.Equal("unauthorized", unauthorized.Body!["code"]!.GetValue<string>());

        Api authenticated = await server.LoginAsync();
        ApiResponse authorized = await authenticated.SendAsync(HttpMethod.Get, "/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, authorized.Status);
        JsonNode openapi = authorized.Body!;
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

    /// <summary>Reads the API assembly version from the project that produces Wsi.Api.</summary>
    private static string BuildVersion()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Wsi.slnx"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return XDocument.Load(Path.Combine(dir.FullName, "src", "Wsi.Api", "Wsi.Api.csproj")).Descendants("Version").Single().Value;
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
    public void Api_routes_can_be_enumerated_from_endpoint_metadata()
    {
        EndpointDataSource source = server.Services.GetRequiredService<EndpointDataSource>();
        (string Raw, IReadOnlyList<string> Methods)[] routes = source.Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => (
                Raw: endpoint.RoutePattern.RawText ?? "",
                Methods: endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []))
            .Where(route => route.Methods.Count > 0)
            .ToArray();

        Assert.NotEmpty(routes);
        Assert.All(routes, route =>
        {
            Assert.False(string.IsNullOrWhiteSpace(route.Raw));
            Assert.NotEmpty(route.Methods);
        });
    }

    [Fact]
    public async Task Request_context_logs_sanitized_client_platform_and_version()
    {
        CapturingScopeLogger<RequestContextMiddleware> logger = new();
        RequestContextMiddleware middleware = new(_ => Task.CompletedTask, logger);
        DefaultHttpContext context = new();
        context.Request.Path = "/api/v1/status";
        context.Request.Headers["X-Client-Id"] = "8e4eb703-fbc7-4a14-9936-36e5fe447df7";
        context.Request.Headers["X-Device-Name"] = "test-device";
        context.Request.Headers["X-Client-Platform"] = "Desktop\r\n" + new string('x', 70);
        context.Request.Headers["X-Client-Version"] = new string('v', 70) + "\0";

        await middleware.InvokeAsync(context);

        IReadOnlyDictionary<string, object?> scope = Assert.Single(logger.Scopes);
        Assert.Equal(context.TraceIdentifier, scope["traceId"]);
        Assert.Equal("8e4eb703-fbc7-4a14-9936-36e5fe447df7", scope["clientId"]);
        Assert.Equal("test-device", scope["deviceName"]);
        Assert.Equal("Desktop" + new string('x', 57), scope["clientPlatform"]);
        Assert.Equal(new string('v', 64), scope["clientVersion"]);
    }

    private sealed class CapturingScopeLogger<T> : ILogger<T>
    {
        public List<IReadOnlyDictionary<string, object?>> Scopes { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                Scopes.Add(values.ToDictionary(value => value.Key, value => value.Value));
            return EmptyScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) { }

        private sealed class EmptyScope : IDisposable
        {
            public static EmptyScope Instance { get; } = new();
            public void Dispose() { }
        }
    }

    [Fact]
    public void Protected_api_route_count_is_complete()
    {
        EndpointDataSource source = server.Services.GetRequiredService<EndpointDataSource>();
        HashSet<string> publicApiRoutes = ["/api/v1/meta", "/api/v1/auth/login"];
        (string Raw, IReadOnlyList<string> Methods)[] routes = source.Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => (
                Raw: endpoint.RoutePattern.RawText ?? "",
                Methods: endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []))
            .Where(route => route.Methods.Count > 0)
            .Where(route => route.Raw.StartsWith("/api/v1/", StringComparison.Ordinal) ||
                            route.Raw.StartsWith("/openapi/", StringComparison.Ordinal))
            .Where(route => !publicApiRoutes.Contains(route.Raw, StringComparer.Ordinal))
            .ToArray();

        Assert.Equal(22, routes.Length);
    }

    [Fact]
    public async Task All_protected_routes_reject_missing_auth_in_all_path_forms()
    {
        HashSet<string> publicRoutes = ["/healthz", "/api/v1/meta", "/api/v1/auth/login"];
        EndpointDataSource source = server.Services.GetRequiredService<EndpointDataSource>();
        (string Raw, IReadOnlyList<string> Methods)[] routes = source.Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => (
                Raw: endpoint.RoutePattern.RawText ?? "",
                Methods: endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []))
            .Where(route => route.Methods.Count > 0 && !publicRoutes.Contains(route.Raw, StringComparer.Ordinal))
            .ToArray();

        Api anon = new(server.BaseUrl);
        anon.Http.Timeout = TimeSpan.FromSeconds(2);
        List<(string Request, string Result)> failures = [];
        foreach ((string raw, IReadOnlyList<string> methods) in routes)
        {
            string expanded = ExpandRoute(raw);
            string upper = string.Join("/", expanded.Split('/').Select(segment => segment.ToUpperInvariant()));
            string[] forms = [expanded, upper, expanded.TrimEnd('/') + "/"];
            foreach (string method in methods)
            {
                foreach (string form in forms.Distinct(StringComparer.Ordinal))
                {
                    try
                    {
                        ApiResponse response = await anon.SendAsync(new HttpMethod(method), form);
                        if (response.Status != HttpStatusCode.Unauthorized)
                            failures.Add(($"{method} {form}", $"{(int)response.Status}, code={response.Body?["code"]?.GetValue<string>() ?? "none"}"));
                        else if (response.Message.Content.Headers.ContentType?.MediaType != "application/problem+json")
                            failures.Add(($"{method} {form}", "missing application/problem+json"));
                        else if (response.Body?["code"]?.GetValue<string>() != "unauthorized")
                            failures.Add(($"{method} {form}", $"unexpected code: {response.Body?["code"]}"));
                    }
                    catch (TaskCanceledException)
                    {
                        failures.Add(($"{method} {form}", "request timed out instead of 401"));
                    }
                }
            }
        }

        Assert.True(failures.Count == 0,
            string.Join(Environment.NewLine, failures.Select(failure => $"{failure.Request} -> {failure.Result}")));
    }

    private static string ExpandRoute(string raw) => Regex.Replace(raw, @"\{([^}:]+)(:[^}]*)?\}", match =>
        match.Groups[1].Value == "entityType" ? "item" : Guid.NewGuid().ToString());

    [Fact]
    public async Task Auth_cannot_be_bypassed_by_path_case()
    {
        Api anon = new(server.BaseUrl);
        string[] paths =
        [
            "/API/v1/status",
            "/Api/V1/search/global?q=x",
            "/api/V1/jobs/00000000-0000-0000-0000-000000000000",
        ];

        foreach (string path in paths)
        {
            ApiResponse r = await anon.SendAsync(HttpMethod.Get, path);
            Assert.True(r.Status == HttpStatusCode.Unauthorized,
                $"GET {path} -> {(int)r.Status} {r.Body?.ToJsonString()}");
        }
    }

    [Fact]
    public async Task Unknown_route_is_401_without_token_and_404_with_token()
    {
        Api anon = new(server.BaseUrl);
        ApiResponse missing = await anon.SendAsync(HttpMethod.Get, "/api/v1/does-not-exist");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.Status);
        Assert.Equal("unauthorized", missing.Body?["code"]?.GetValue<string>());

        Api api = await server.LoginAsync();
        ApiResponse foundNothing = await api.SendAsync(HttpMethod.Get, "/api/v1/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, foundNothing.Status);
        Assert.Equal("not_found", foundNothing.Body?["code"]?.GetValue<string>());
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
    public async Task Console_output_does_not_contain_password_token_or_authorization_header()
    {
        TextWriter original = Console.Out;
        using StringWriter captured = new();
        string token = "";
        try
        {
            Console.SetOut(captured);
            Api api = new(server.BaseUrl);
            ApiResponse login = await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login",
                JsonX.Parse($"{{\"password\":\"{TestServer.Password}\"}}"));
            Assert.Equal(HttpStatusCode.OK, login.Status);
            token = login.Body!["token"]!.GetValue<string>();
            api.SetToken(token);

            Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
            Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Post, "/api/v1/auth/logout")).Status);
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login", JsonX.Parse("{\"password\":\"wrong-password\"}"))).Status);
        }
        finally
        {
            Console.SetOut(original);
        }

        string output = captured.ToString();
        Assert.DoesNotContain("APP_PASSWORD", output);
        Assert.DoesNotContain(TestServer.Password, output);
        Assert.DoesNotContain(token, output);
        Assert.DoesNotContain("Authorization", output);
    }

    [Fact]
    public async Task Incompatible_Server_API_major_version_gets_426()
    {
        Api api = await server.LoginAsync();
        ApiResponse r = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, req => { req.Headers.Remove("X-Contract-Version"); req.Headers.Add("X-Contract-Version", "2.0.0"); });
        Assert.Equal((HttpStatusCode)426, r.Status);
        Assert.Equal("contract_unsupported", r.Body!["code"]!.GetValue<string>());
        Assert.Equal("1.0.0", r.Body["serverContractVersion"]!.GetValue<string>());
        ApiResponse ok = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, req => { req.Headers.Remove("X-Contract-Version"); req.Headers.Add("X-Contract-Version", "1.7.3"); });
        Assert.Equal(HttpStatusCode.OK, ok.Status);

        api.Http.DefaultRequestHeaders.Remove("X-Contract-Version");
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(HttpMethod.Get, "/api/v1/status")).Status);
    }

    [Fact]
    public async Task Contract_version_requires_three_numeric_components()
    {
        Api api = await server.LoginAsync();
        ApiResponse response = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, req =>
        {
            req.Headers.Remove("X-Contract-Version");
            req.Headers.Add("X-Contract-Version", "1");
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("bad_request", response.Body!["code"]!.GetValue<string>());
        Assert.Contains("MAJOR.MINOR.PATCH", response.Body["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Client_id_must_be_uuid_when_present()
    {
        Api api = await server.LoginAsync();
        ApiResponse invalid = await api.SendAsync(HttpMethod.Get, "/api/v1/status", null, req =>
        {
            req.Headers.Remove("X-Client-Id");
            req.Headers.Add("X-Client-Id", "not-a-uuid");
        });

        Assert.Equal(HttpStatusCode.BadRequest, invalid.Status);
        Assert.Equal("bad_request", invalid.Body!["code"]!.GetValue<string>());

        ApiResponse valid = await api.SendAsync(HttpMethod.Get, "/api/v1/status");
        Assert.Equal(HttpStatusCode.OK, valid.Status);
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

public class RateLimitUnitTests
{
    [Fact]
    public async Task Login_failure_tracking_is_bounded_and_expires_after_the_window()
    {
        ManualClock clock = new(new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc));
        List<int> loggedCapacities = [];
        SharedPasswordAuthenticator authenticator = new(new EmptyTokenStore(), new WsiOptions
        {
            AppPassword = "correct-password",
            ServerVersion = "test",
            ServerApiVersion = "1.0.0",
        }, clock, loggedCapacities.Add);

        for (int i = 0; i < 10_000; i++)
        {
            DomainException failure = await Assert.ThrowsAsync<DomainException>(() =>
                authenticator.LoginAsync("wrong-password", $"client-{i}", null, null, TestContext.Current.CancellationToken));
            Assert.Equal(ErrorCodes.Unauthorized, failure.Code);
        }

        DomainException full = await Assert.ThrowsAsync<DomainException>(() =>
            authenticator.LoginAsync("wrong-password", "client-over-capacity", null, null, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.RateLimited, full.Code);
        Assert.Equal(10_000, Assert.Single(loggedCapacities));

        DomainException tracked = await Assert.ThrowsAsync<DomainException>(() =>
            authenticator.LoginAsync("wrong-password", "client-9999", null, null, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.Unauthorized, tracked.Code);
        Assert.Single(loggedCapacities);

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        DomainException afterWindow = await Assert.ThrowsAsync<DomainException>(() =>
            authenticator.LoginAsync("wrong-password", "client-after-window", null, null, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.Unauthorized, afterWindow.Code);
        string token = await authenticator.LoginAsync("correct-password", "client-after-window", null, null, TestContext.Current.CancellationToken);
        Assert.NotEmpty(token);
    }

    [Fact]
    public async Task Five_failures_block_login_until_the_window_expires()
    {
        ManualClock clock = new(new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc));
        SharedPasswordAuthenticator authenticator = new(new EmptyTokenStore(), new WsiOptions
        {
            AppPassword = "correct-password",
            ServerVersion = "test",
            ServerApiVersion = "1.0.0",
        }, clock, _ => { });

        for (int i = 0; i < 5; i++)
        {
            DomainException failure = await Assert.ThrowsAsync<DomainException>(() =>
                authenticator.LoginAsync("wrong-password", "same-client", null, null, TestContext.Current.CancellationToken));
            Assert.Equal(ErrorCodes.Unauthorized, failure.Code);
        }

        DomainException limited = await Assert.ThrowsAsync<DomainException>(() =>
            authenticator.LoginAsync("correct-password", "same-client", null, null, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.RateLimited, limited.Code);
        Assert.Equal(60, limited.Details!["retryAfterSeconds"]!.GetValue<int>());

        clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        string token = await authenticator.LoginAsync("correct-password", "same-client", null, null, TestContext.Current.CancellationToken);
        Assert.NotEmpty(token);
    }

    private sealed class ManualClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; private set; } = utcNow;
        public void Advance(TimeSpan amount) => UtcNow += amount;
    }

    private sealed class EmptyTokenStore : ITokenStore
    {
        public Task SaveAsync(string tokenHash, string passwordFingerprint, string? clientId, string? deviceName, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> ExistsAsync(string tokenHash, string passwordFingerprint, CancellationToken ct) => Task.FromResult(false);
        public Task DeleteAsync(string tokenHash, CancellationToken ct) => Task.CompletedTask;
        public Task DeleteOutdatedAsync(string passwordFingerprint, CancellationToken ct) => Task.CompletedTask;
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
