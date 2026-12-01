using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wsi.Api;
using Wsi.Domain;
using Xunit;
using Xunit.Sdk;
using UglyToad.PdfPig;

namespace Wsi.Tests;

public static class PdfText
{
    public static string Extract(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return string.Join("\n", document.GetPages().Select(page => page.Text));
    }
}

public static class ToolLocator
{
    public static string Require(string tool)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        string envName = tool switch
        {
            "pg_dump" => "PG_DUMP_PATH",
            "pg_restore" => "PG_RESTORE_PATH",
            _ => $"{tool.ToUpperInvariant().Replace('-', '_')}_PATH"
        };

        string? configured = Environment.GetEnvironmentVariable(envName);
        if (!string.IsNullOrWhiteSpace(configured) && IsExecutable(configured))
            return Path.GetFullPath(configured);

        if (tool == "pg_restore" && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PG_DUMP_PATH")))
        {
            string dump = Environment.GetEnvironmentVariable("PG_DUMP_PATH")!;
            string candidate = Path.Combine(Path.GetDirectoryName(dump) ?? "", OperatingSystem.IsWindows() ? "pg_restore.exe" : "pg_restore");
            if (IsExecutable(candidate)) return Path.GetFullPath(candidate);
        }

        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory.Trim(), OperatingSystem.IsWindows() && !tool.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? tool + ".exe" : tool);
            if (IsExecutable(candidate)) return Path.GetFullPath(candidate);
        }

        if (OperatingSystem.IsWindows())
        {
            string standard = $@"C:\Program Files\PostgreSQL\17\bin\{tool}.exe";
            if (IsExecutable(standard)) return standard;

            if (Environment.GetEnvironmentVariable("WSI_TEST_DISABLE_DOCKER_TOOLS") != "1")
            {
                string? dockerWrapper = DockerWrapper(tool);
                if (dockerWrapper is not null) return dockerWrapper;
            }
        }

        throw new InvalidOperationException(tool switch
        {
            "pg_dump" => "pg_dump not found: install PostgreSQL 17 client tools or set PG_DUMP_PATH (see docs/DEVELOPMENT.md)",
            "pg_restore" => "pg_restore not found: install PostgreSQL 17 client tools or set PG_RESTORE_PATH (see docs/DEVELOPMENT.md)",
            _ => $"{tool} not found: install the required tool or set {envName} (see docs/DEVELOPMENT.md)"
        });
    }

    private static string? DockerWrapper(string tool)
    {
        DirectoryInfo? dir = new(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            string compose = Path.Combine(dir.FullName, "tests", "compose.tests.yaml");
            string launcher = Path.Combine(dir.FullName, "tools", "pg-tool", "publish", "pg-tool.exe");
            if (File.Exists(compose) && File.Exists(launcher))
            {
                try
                {
                    ProcessStartInfo psi = new("docker") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                    psi.ArgumentList.Add("compose");
                    psi.ArgumentList.Add("-f");
                    psi.ArgumentList.Add(compose);
                    psi.ArgumentList.Add("exec");
                    psi.ArgumentList.Add("-T");
                    psi.ArgumentList.Add("postgres");
                    psi.ArgumentList.Add(tool);
                    psi.ArgumentList.Add("--version");
                    using Process process = Process.Start(psi)!;
                    process.WaitForExit();
                    if (process.ExitCode != 0) return null;

                    string wrapperDir = Path.Combine(Path.GetTempPath(), "wsi-test-tools");
                    Directory.CreateDirectory(wrapperDir);
                    string wrapper = Path.Combine(wrapperDir, tool + ".exe");
                    File.Copy(launcher, wrapper, true);
                    return wrapper;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
            }
            dir = dir.Parent;
        }
        return null;
    }

    private static bool IsExecutable(string path)
    {
        try { return File.Exists(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}

/// <summary>
/// Resolves the administrator connection string for the integration tests (WSI_TEST_PG) and, when the
/// database cannot be reached, reports exactly what this test process received (never the password).
/// </summary>
public static class TestDatabase
{
    public const string EnvName = "WSI_TEST_PG";
    private const string DefaultConnection = "Host=localhost;Port=5432;Username=postgres;Password=postgres";
    /// <summary>Reserved for the server database; local tests must never use it.</summary>
    private const int ReservedServerPort = 55432;

    public static string AdminConnectionString()
    {
        string? raw = Environment.GetEnvironmentVariable(EnvName);
        string admin = string.IsNullOrWhiteSpace(raw) ? DefaultConnection : raw;
        NpgsqlConnectionStringBuilder builder;
        try { builder = new NpgsqlConnectionStringBuilder(admin); }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"{EnvName} is not a valid Npgsql connection string. {Describe()}", ex);
        }
        if (builder.Port == ReservedServerPort)
            throw new InvalidOperationException(
                $"The test process received port {ReservedServerPort}, which is reserved for the server database; local tests use 55433. {Describe()}");
        return admin;
    }

    public static async Task OpenAsync(NpgsqlConnection connection)
    {
        try { await connection.OpenAsync(); }
        catch (NpgsqlException ex)
        {
            throw new InvalidOperationException(
                $"Cannot connect to PostgreSQL at {connection.Host}:{connection.Port}. {Describe()}", ex);
        }
    }

    private static string Describe()
    {
        string? raw = Environment.GetEnvironmentVariable(EnvName);
        string wsi;
        if (raw is null) wsi = "<not set>";
        else
        {
            try
            {
                NpgsqlConnectionStringBuilder b = new(raw);
                wsi = $"Host={b.Host};Port={b.Port};Username={b.Username}";
            }
            catch (ArgumentException) { wsi = $"<unparsable, {raw.Length} chars, starts with '{raw[..Math.Min(12, raw.Length)]}'>"; }
        }
        string other = string.Join(", ", new[] { "PGHOST", "PGPORT", "PGSERVICE", "PGSERVICEFILE", "PGSYSCONFDIR", "PGPASSFILE" }
            .Select(n => $"{n}={Environment.GetEnvironmentVariable(n) ?? "<not set>"}"));
        return $"{EnvName} seen by this process: {wsi}. {other}. Process: {Environment.ProcessPath} (pid {Environment.ProcessId}).";
    }
}

/// <summary>
/// Starts the real application in-process against a throw-away PostgreSQL database.
/// The server is taken from WSI_TEST_PG (default: Host=localhost;Username=postgres;Password=postgres); see docs/DEVELOPMENT.md.
/// </summary>
public sealed class TestServer : IAsyncLifetime
{
    public const string Password = "test-password";
    public string CurrentPassword { get; private set; } = Password;
    private WebApplication? _app;
    private string _db = "";
    private string _admin = "";
    private string _conn = "";

    public string BaseUrl { get; private set; } = "";
    public string Dir { get; private set; } = "";
    public string FilesDir => Path.Combine(Dir, "files");
    public string BackupsDir => Path.Combine(Dir, "backups");
    public string ConnectionString => _conn;
    public IServiceProvider Services => _app!.Services;

    public async ValueTask InitializeAsync()
    {
        _admin = TestDatabase.AdminConnectionString();
        _db = "wsi_test_" + Guid.NewGuid().ToString("N")[..12];
        await using (NpgsqlConnection c = new(_admin))
        {
            await TestDatabase.OpenAsync(c);
            await using (NpgsqlCommand version = new("SHOW server_version_num", c))
            {
                string? versionText = (await version.ExecuteScalarAsync())?.ToString();
                if (!int.TryParse(versionText, out int versionNumber) || versionNumber < 170000)
                    throw new InvalidOperationException($"PostgreSQL 17 is required for WSI tests; server_version_num={versionText ?? "unknown"}. Start tests/compose.tests.yaml.");
            }
            await using NpgsqlCommand cmd = new($"CREATE DATABASE {_db}", c);
            await cmd.ExecuteNonQueryAsync();
        }
        _conn = new NpgsqlConnectionStringBuilder(_admin) { Database = _db }.ConnectionString;
        Dir = Path.Combine(Path.GetTempPath(), _db);
        await StartAsync();
    }

    private async Task StartAsync()
    {
        _app = WsiHost.Build([], new Dictionary<string, string?>
        {
            ["DB_CONNECTION_STRING"] = _conn, ["APP_PASSWORD"] = CurrentPassword, ["POSTGRES_PASSWORD"] = "postgres",
            ["FILES_DIR"] = FilesDir, ["BACKUPS_DIR"] = BackupsDir,
            ["HTTP_PORT"] = ReserveTcpPort().ToString(), ["BACKUP_CRON"] = "0 0 31 2 *", ["LOG_LEVEL"] = "Warning",
        });
        await _app.StartAsync();
        string addr = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseUrl = addr.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost").TrimEnd('/');
    }

    public async Task StopAppAsync()
    {
        await _app!.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    public Task StartAppAsync() => StartAsync();

    /// <summary>Restarts the application against the same database (optionally forgetting the epoch copy in the file store).</summary>
    public async Task RestartAsync(bool deleteEpochFile, string? newPassword = null)
    {
        if (newPassword is not null) CurrentPassword = newPassword;
        await StopAppAsync();
        if (deleteEpochFile) File.Delete(Path.Combine(FilesDir, "epoch"));
        await StartAsync();
    }

    public async Task<Api> LoginAsync()
    {
        Api api = new(BaseUrl);
        ApiResponse r = await api.SendAsync(HttpMethod.Post, "/api/v1/auth/login", JsonX.Parse($"{{\"password\":\"{CurrentPassword}\"}}"));
        Assert.Equal(HttpStatusCode.OK, r.Status);
        api.SetToken(r.Body!["token"]!.GetValue<string>());
        return api;
    }

    private static int ReserveTcpPort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        NpgsqlConnection.ClearAllPools();
        try
        {
            await using NpgsqlConnection c = new(_admin);
            await c.OpenAsync();
            await using NpgsqlCommand cmd = new($"DROP DATABASE IF EXISTS {_db} WITH (FORCE)", c);
            await cmd.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException) { }
        try { Directory.Delete(Dir, true); } catch (IOException) { }
    }
}

public sealed record ApiResponse(HttpStatusCode Status, JsonNode? Body, HttpResponseMessage Message);

/// <summary>Thin JSON client with helpers to build Server API mutations.</summary>
public sealed class Api
{
    private readonly HttpClient _http;
    public string BaseUrl { get; }

    public Api(string baseUrl)
    {
        BaseUrl = baseUrl;
        _http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip }) { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.Add("X-Contract-Version", "1.0.0");
        _http.DefaultRequestHeaders.Add("X-Client-Id", Guid.NewGuid().ToString());
        _http.DefaultRequestHeaders.Add("X-Device-Name", Uri.EscapeDataString("Тестовий ПК"));
    }

    public HttpClient Http => _http;

    public void SetToken(string token) => _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public async Task<ApiResponse> SendAsync(HttpMethod method, string path, JsonNode? body = null, Action<HttpRequestMessage>? tweak = null)
    {
        HttpRequestMessage req = new(method, path);
        if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        tweak?.Invoke(req);
        HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead);
        string text = await resp.Content.ReadAsStringAsync();
        JsonNode? parsed = null;
        if (text.Length > 0 && (resp.Content.Headers.ContentType?.MediaType?.Contains("json") ?? false)) parsed = JsonNode.Parse(text);
        return new ApiResponse(resp.StatusCode, parsed, resp);
    }

    public async Task<JsonObject> GetOkAsync(string path)
    {
        ApiResponse r = await SendAsync(HttpMethod.Get, path);
        Assert.True(r.Status == HttpStatusCode.OK, $"GET {path} -> {(int)r.Status} {r.Body?.ToJsonString()}");
        return (JsonObject)r.Body!;
    }

    public async Task<JsonObject> PostOkAsync(string path, JsonNode body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        ApiResponse r = await SendAsync(HttpMethod.Post, path, body);
        Assert.True(r.Status == expected, $"POST {path} -> {(int)r.Status} {r.Body?.ToJsonString()}");
        return (JsonObject)r.Body!;
    }

    // ---- mutations ----
    public static string Now() => Fmt.Ts(DateTime.UtcNow);

    public static JsonObject Upsert(string type, Guid id, JsonObject fields, long? baseRev = null, Guid? mutationId = null, params Guid[] dependsOn) => new()
    {
        ["mutationId"] = Fmt.G(mutationId ?? Guid.NewGuid()), ["type"] = "upsert", ["occurredAt"] = Now(), ["entityType"] = type,
        ["id"] = Fmt.G(id), ["baseRev"] = baseRev, ["fields"] = fields, ["dependsOn"] = JsonX.ArrayOf(dependsOn),
    };

    public static JsonObject Delete(string type, Guid id) => new()
    {
        ["mutationId"] = Fmt.G(Guid.NewGuid()), ["type"] = "delete", ["occurredAt"] = Now(), ["entityType"] = type, ["id"] = Fmt.G(id),
    };

    public static JsonObject Restore(string type, Guid id) => new()
    {
        ["mutationId"] = Fmt.G(Guid.NewGuid()), ["type"] = "restore", ["occurredAt"] = Now(), ["entityType"] = type, ["id"] = Fmt.G(id),
    };

    public static JsonObject Stock(Guid itemId, string kind, string quantity, Guid? from = null, Guid? to = null, Guid? loc = null,
        Guid? project = null, string? reason = null) => new()
    {
        ["mutationId"] = Fmt.G(Guid.NewGuid()), ["type"] = "stock", ["occurredAt"] = Now(), ["itemId"] = Fmt.G(itemId), ["kind"] = kind,
        ["quantity"] = quantity, ["fromLocationId"] = JsonX.FromGuid(from), ["toLocationId"] = JsonX.FromGuid(to),
        ["locationId"] = JsonX.FromGuid(loc), ["projectId"] = JsonX.FromGuid(project), ["reason"] = reason, ["note"] = null,
    };

    public async Task<JsonObject> PushAsync(params JsonObject[] mutations)
    {
        JsonArray arr = new();
        foreach (JsonObject m in mutations) arr.Add(m.DeepClone());
        return await PostOkAsync("/api/v1/sync/push", new JsonObject { ["mutations"] = arr });
    }

    /// <summary>Pushes one mutation and returns its result item.</summary>
    public async Task<JsonObject> OneAsync(JsonObject mutation) => (JsonObject)(await PushAsync(mutation))["results"]![0]!;

    /// <summary>Updates an entity using its current revision as baseRev; returns the raw result item.</summary>
    public async Task<JsonObject> UpdateAsync(string type, Guid id, JsonObject fields)
    {
        long? rev = (await EntityAsync(type, id))!.Long("rev");
        return await OneAsync(Upsert(type, id, fields, rev));
    }

    public async Task<JsonObject> UpdateOkAsync(string type, Guid id, JsonObject fields)
    {
        JsonObject r = await UpdateAsync(type, id, fields);
        Assert.True(r.Str("status") == "applied", "update was not applied: " + r.ToJsonString());
        return r;
    }

    public async Task<JsonObject> AppliedAsync(JsonObject mutation)
    {
        JsonObject r = await OneAsync(mutation);
        Assert.True(r.Str("status") == "applied", "mutation was not applied: " + r.ToJsonString());
        return r;
    }

    // ---- reading state through the public sync API ----
    public async Task<List<JsonObject>> ChangesAsync(long since = 0)
    {
        List<JsonObject> all = new();
        while (true)
        {
            JsonObject page = await GetOkAsync($"/api/v1/sync/changes?since={since}&limit=2000");
            foreach (JsonNode? c in page.Arr("changes")!) all.Add((JsonObject)c!);
            if (!page.Bool("hasMore")) return all;
            since = page.Long("nextRev")!.Value;
        }
    }

    /// <summary>Latest change record of an entity (including tombstones), or null when it has never existed.</summary>
    public async Task<JsonObject?> ChangeAsync(string type, Guid id) =>
        (await ChangesAsync()).FirstOrDefault(c => c.Str("entityType") == type && c.Str("id") == Fmt.G(id));

    /// <summary>Current data of a live entity; null when deleted or unknown.</summary>
    public async Task<JsonObject?> EntityAsync(string type, Guid id) => (await ChangeAsync(type, id))?.Obj("data");

    public async Task<List<JsonObject>> LiveAsync(string type) =>
        (await ChangesAsync()).Where(c => c.Str("entityType") == type && !c.Bool("deleted")).Select(c => c.Obj("data")!).ToList();

    // ---- entity factories ----
    public async Task<Guid> UomAsync(string symbol) =>
        (await LiveAsync("uom")).First(u => u.Str("symbol") == symbol).GuidOf("id")!.Value;

    public async Task<Guid> NewItemAsync(string name, string mode = "quantity", JsonObject? extra = null, string uom = "шт")
    {
        Guid id = Guid.NewGuid();
        JsonObject f = new() { ["name"] = name, ["trackingMode"] = mode };
        if (mode == "quantity") f["uomId"] = Fmt.G(await UomAsync(uom));
        if (extra is not null) foreach (KeyValuePair<string, JsonNode?> kv in extra) f[kv.Key] = kv.Value?.DeepClone();
        await AppliedAsync(Upsert("item", id, f));
        return id;
    }

    public async Task<Guid> NewLocationAsync(string name, Guid? parent = null)
    {
        Guid id = Guid.NewGuid();
        await AppliedAsync(Upsert("location", id, new JsonObject { ["name"] = name, ["parentId"] = JsonX.FromGuid(parent) }));
        return id;
    }

    public async Task<Guid> NewProjectAsync(string name, string? status = null)
    {
        Guid id = Guid.NewGuid();
        JsonObject f = new() { ["name"] = name };
        if (status is not null) f["status"] = status;
        await AppliedAsync(Upsert("project", id, f));
        return id;
    }

    public async Task<Guid> NewCategoryAsync(string name, Guid? parent = null)
    {
        Guid id = Guid.NewGuid();
        await AppliedAsync(Upsert("category", id, new JsonObject { ["name"] = name, ["parentId"] = JsonX.FromGuid(parent) }));
        return id;
    }

    public async Task<decimal> TotalAsync(Guid itemId)
    {
        IEnumerable<JsonObject> entries = (await LiveAsync("stockEntry")).Where(e => e.GuidOf("itemId") == itemId);
        return entries.Sum(e => e.Dec("quantity") ?? 0);
    }

    public static async Task EventuallyAsync(Func<Task<bool>> condition, string what, int seconds = 20)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (await condition()) return;
            await Task.Delay(150);
        }
        throw new XunitException("Condition not reached in time: " + what);
    }

    public async Task<JsonObject> WaitJobAsync(Guid jobId, int seconds = 60)
    {
        JsonObject? job = null;
        await EventuallyAsync(async () =>
        {
            job = await GetOkAsync($"/api/v1/jobs/{jobId}");
            return job.Str("status") is "succeeded" or "failed";
        }, "job " + jobId, seconds);
        return job!;
    }
}
