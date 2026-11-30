using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.IO.Compression;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Options;
using Npgsql;
using Wsi.Application;
using Wsi.Domain;
using Wsi.Infrastructure;

namespace Wsi.Api;

public static class WsiHost
{
    /// <summary>Server version: the single source is <c>&lt;Version&gt;</c> in the target assembly's .csproj (without the +commit suffix).</summary>
    public static readonly string ServerVersion = ReadServerVersion();
    public const string ServerApiVersion = "1.0.0";

    private static string ReadServerVersion()
    {
        string version = typeof(WsiHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? throw new InvalidOperationException("The assembly has no informational version; check <Version> in the target assembly's .csproj.");
        int plus = version.IndexOf('+');
        return plus < 0 ? version : version[..plus];
    }

    /// <summary>Builds the web application. <paramref name="overrides"/> lets tests supply configuration values.</summary>
    public static WebApplication Build(string[] args, IDictionary<string, string?>? overrides = null)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        if (overrides is not null) builder.Configuration.AddInMemoryCollection(overrides);
        ConfigurationManager cfg = builder.Configuration;

        WsiOptions options = LoadOptions(cfg);
        string connection = BuildConnectionString(cfg);

        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(o =>
        {
            o.IncludeScopes = true;
            o.UseUtcTimestamp = true;
            o.TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z' ";
            o.JsonWriterOptions = new System.Text.Json.JsonWriterOptions { Indented = false };
        });
        builder.Logging.SetMinimumLevel(Enum.TryParse<LogLevel>(cfg["LOG_LEVEL"], true, out LogLevel lvl) ? lvl : LogLevel.Information);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        builder.Services.AddWsi(options, connection);
        builder.Services.AddAuthentication("Bearer")
            .AddScheme<AuthenticationSchemeOptions, BearerHandler>("Bearer", null);
        builder.Services.AddAuthorization(o =>
            o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        builder.Services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            o.Providers.Add<GzipCompressionProvider>();
            o.MimeTypes = ["application/json", "application/problem+json", "text/csv"];
        });
        builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);

        int port = int.TryParse(cfg["HTTP_PORT"], out int p) ? p : 9992;
        string? certPath = cfg["TLS_CERT_PATH"];
        string? keyPath = cfg["TLS_KEY_PATH"];
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = null;
            k.Limits.MinRequestBodyDataRate = null;
            k.AddServerHeader = false;
            bool tls = !string.IsNullOrEmpty(certPath) && !string.IsNullOrEmpty(keyPath);
            bool external = new[] { "urls", "ASPNETCORE_URLS", "HTTP_PORTS", "ASPNETCORE_HTTP_PORTS" }.Any(key => cfg[key] is not null);
            if (tls) k.ListenAnyIP(port, l => l.UseHttps(X509Certificate2.CreateFromPemFile(certPath!, keyPath)));
            else if (!external) k.ListenAnyIP(port);
        });

        WebApplication app = builder.Build();
        app.UseMiddleware<ErrorMiddleware>();
        app.UseResponseCompression();
        app.UseMiddleware<RequestContextMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        Endpoints.Map(app);
        app.MapFallback(ctx => Problem.WriteAsync(ctx, 404, ErrorCodes.NotFound, "No such endpoint", null));
        return app;
    }

    public static WsiOptions LoadOptions(IConfiguration cfg)
    {
        Dictionary<string, string?> values = cfg.AsEnumerable()
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.OrdinalIgnoreCase);
        List<string> errors = [.. WsiConfigValidator.Validate(values)];
        ValidateWritableDirectory(values, "FILES_DIR", "/data/files", errors);
        ValidateWritableDirectory(values, "BACKUPS_DIR", "/data/backups", errors);
        if (errors.Count > 0)
            throw new ConfigurationException(errors);

        string password = cfg["APP_PASSWORD"]!;
        string Get(string key, string def) => string.IsNullOrWhiteSpace(cfg[key]) ? def : cfg[key]!;
        int GetInt(string key, int def) => int.TryParse(cfg[key], out int v) ? v : def;
        return new WsiOptions
        {
            AppPassword = password,
            DefaultCurrency = Get("DEFAULT_CURRENCY", "UAH"),
            TrashRetentionDays = GetInt("TRASH_RETENTION_DAYS", 30),
            MaxUploadBytes = long.TryParse(cfg["MAX_UPLOAD_BYTES"], out long m) ? m : 0,
            BackupCron = Get("BACKUP_CRON", "0 3 * * *"),
            BackupKeep = GetInt("BACKUP_KEEP", 14),
            TimeZone = Get("TZ", "Europe/Kyiv"),
            FilesDir = Get("FILES_DIR", "/data/files"),
            BackupsDir = Get("BACKUPS_DIR", "/data/backups"),
            ServerVersion = ServerVersion,
            ServerApiVersion = ServerApiVersion,
        };
    }

    private static void ValidateWritableDirectory(IReadOnlyDictionary<string, string?> values, string key,
        string defaultPath, ICollection<string> errors)
    {
        string path = values.GetValueOrDefault(key) is { Length: > 0 } configured ? configured : defaultPath;
        string testPath = string.Empty;
        try
        {
            Directory.CreateDirectory(path);
            testPath = Path.Combine(path, $".wsi-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(testPath, "write test");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException)
        {
            errors.Add($"{key}='{path}': expected a writable directory; {ex.Message}");
        }
        finally
        {
            if (testPath.Length > 0)
            {
                try { File.Delete(testPath); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    errors.Add($"{key}='{path}': temporary write test could not be removed; {ex.Message}");
                }
            }
        }
    }

    public static string BuildConnectionString(IConfiguration cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg["DB_CONNECTION_STRING"])) return cfg["DB_CONNECTION_STRING"]!;
        NpgsqlConnectionStringBuilder b = new()
        {
            Host = cfg["DB_HOST"] ?? "db",
            Port = int.TryParse(cfg["DB_PORT"], out int p) ? p : 5432,
            Database = cfg["POSTGRES_DB"] ?? "wsi",
            Username = cfg["POSTGRES_USER"] ?? "wsi",
            Password = cfg["POSTGRES_PASSWORD"] ?? "",
            MaxPoolSize = 30,
        };
        return b.ConnectionString;
    }

    public static async Task WaitForDatabaseAsync(IConfiguration cfg, Action<string>? onAttempt = null)
    {
        Dictionary<string, string?> values = cfg.AsEnumerable()
            .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.OrdinalIgnoreCase);
        await WaitForDatabaseAsync(values, onAttempt);
    }

    public static async Task WaitForDatabaseAsync(IReadOnlyDictionary<string, string?> values, Action<string>? onAttempt = null)
    {
        string host = values.GetValueOrDefault("DB_HOST") is { Length: > 0 } h ? h : "db";
        string portText = values.GetValueOrDefault("DB_PORT") is { Length: > 0 } p ? p : "5432";
        string timeoutText = values.GetValueOrDefault("DB_STARTUP_TIMEOUT_SECONDS") is { Length: > 0 } t ? t : "60";
        int timeout = int.TryParse(timeoutText, out int parsedTimeout) ? parsedTimeout : 60;

        string connectionString;
        if (!string.IsNullOrWhiteSpace(values.GetValueOrDefault("DB_CONNECTION_STRING")))
            connectionString = values["DB_CONNECTION_STRING"]!;
        else
        {
            NpgsqlConnectionStringBuilder builder = new()
            {
                Host = host,
                Port = int.TryParse(portText, out int parsedPort) ? parsedPort : 5432,
                Database = values.GetValueOrDefault("POSTGRES_DB") is { Length: > 0 } db ? db : "wsi",
                Username = values.GetValueOrDefault("POSTGRES_USER") is { Length: > 0 } user ? user : "wsi",
                Password = values.GetValueOrDefault("POSTGRES_PASSWORD") ?? "",
                Timeout = 2,
            };
            connectionString = builder.ConnectionString;
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        Exception? lastException = null;
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(timeout))
        {
            try
            {
                await using NpgsqlConnection connection = new(connectionString);
                await connection.OpenAsync();
                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                lastException = ex;
                int elapsed = (int)Math.Floor(stopwatch.Elapsed.TotalSeconds);
                onAttempt?.Invoke($"database not reachable at {host}:{portText} after {elapsed} s: {ex.Message}");
            }

            int remainingMs = (int)Math.Max(0, TimeSpan.FromSeconds(timeout).TotalMilliseconds - stopwatch.ElapsedMilliseconds);
            if (remainingMs > 0)
                await Task.Delay(Math.Min(2000, remainingMs));
        }

        string reason = lastException?.Message.Split('\n')[0] ?? "connection failed";
        throw new DatabaseUnavailableException($"database not reachable at {host}:{portText} after {timeout} s: {reason}");
    }

    public static async Task<int> HealthCheckAsync()
    {
        try
        {
            string port = Environment.GetEnvironmentVariable("HTTP_PORT") ?? "9992";
            string scheme = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TLS_CERT_PATH")) ? "http" : "https";
            HttpClientHandler handler = new() { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
            using HttpClient c = new(handler) { Timeout = TimeSpan.FromSeconds(4) };
            HttpResponseMessage r = await c.GetAsync($"{scheme}://localhost:{port}/healthz");
            return r.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException) { return 1; }
        catch (TaskCanceledException) { return 1; }
    }
}

/// <summary>Maps exceptions to application/problem+json (Server API section 2.11).</summary>
public sealed class ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> log)
{
    public static int StatusFor(string code) => code switch
    {
        ErrorCodes.BadRequest or ErrorCodes.ValidationFailed or ErrorCodes.ChecksumMismatch => 400,
        ErrorCodes.Unauthorized => 401,
        ErrorCodes.NotFound or ErrorCodes.ReferenceNotFound or ErrorCodes.ThumbnailNotAvailable => 404,
        ErrorCodes.Conflict or ErrorCodes.AlreadyExists or ErrorCodes.InUse or ErrorCodes.NotEmpty => 409,
        ErrorCodes.ResyncRequired => 410,
        ErrorCodes.PayloadTooLarge => 413,
        ErrorCodes.ContractUnsupported => 426,
        ErrorCodes.RateLimited => 429,
        ErrorCodes.ServiceUnavailable => 503,
        ErrorCodes.NotImplemented => 501,
        _ => 500,
    };

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (DomainException ex)
        {
            await Problem.WriteAsync(ctx, StatusFor(ex.Code), ex.Code, ex.Message, ex.Details);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException or FormatException)
        {
            await Problem.WriteAsync(ctx, 400, ErrorCodes.BadRequest, "Malformed request: " + ex.Message, null);
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // client went away
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Unhandled exception for {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
            if (!ctx.Response.HasStarted) await Problem.WriteAsync(ctx, 500, ErrorCodes.InternalError, "Internal server error", null);
        }
    }
}

public static class Problem
{
    public static async Task WriteAsync(HttpContext ctx, int status, string code, string message, JsonObject? details, JsonObject? extra = null)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/problem+json; charset=utf-8";
        if (code == ErrorCodes.RateLimited && details?.Long("retryAfterSeconds") is { } ra)
            ctx.Response.Headers.RetryAfter = ra.ToString(CultureInfo.InvariantCulture);
        JsonObject body = new()
        {
            ["type"] = "about:blank", ["title"] = code.Replace('_', ' '), ["status"] = status, ["code"] = code, ["message"] = message,
            ["details"] = details?.DeepClone(), ["traceId"] = ctx.TraceIdentifier,
        };
        if (extra is not null) foreach (KeyValuePair<string, JsonNode?> kv in extra) body[kv.Key] = kv.Value?.DeepClone();
        await ctx.Response.WriteAsync(body.ToJson());
    }
}

/// <summary>Server API version check and per-request logging scope (client id, device).</summary>
public sealed class RequestContextMiddleware(RequestDelegate next, ILogger<RequestContextMiddleware> log)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.Request.Path != "/healthz")
        {
            string v = ctx.Request.Headers["X-Contract-Version"].ToString();
            if (v.Length > 0)
            {
                if (!Regex.IsMatch(v, @"\A[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant))
                {
                    await Problem.WriteAsync(ctx, 400, ErrorCodes.BadRequest,
                        "X-Contract-Version must use MAJOR.MINOR.PATCH format", null);
                    return;
                }

                string major = v.Split('.')[0];
                if (major != WsiHost.ServerApiVersion.Split('.')[0])
                {
                    await Problem.WriteAsync(ctx, 426, ErrorCodes.ContractUnsupported,
                        $"Server implements Server API {WsiHost.ServerApiVersion}; client sent {v}", null,
                        new JsonObject { ["serverContractVersion"] = WsiHost.ServerApiVersion });
                    return;
                }
            }

            string clientId = ctx.Request.Headers["X-Client-Id"].ToString();
            if (clientId.Length > 0 && !Guid.TryParse(clientId, out _))
            {
                await Problem.WriteAsync(ctx, 400, ErrorCodes.BadRequest, "X-Client-Id must be a UUID", null);
                return;
            }
        }
        ctx.Response.OnStarting(() =>
        {
            IHeaderDictionary h = ctx.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            if (!h.ContainsKey("Cache-Control") && (ctx.Response.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false))
                h["Cache-Control"] = "no-store";
            return Task.CompletedTask;
        });
        ActorContext actor = ApiActor.From(ctx);
        ctx.Items["actor"] = actor;
        using (log.BeginScope(new Dictionary<string, object?>
               {
                   ["traceId"] = ctx.TraceIdentifier, ["clientId"] = actor.ClientId, ["deviceName"] = actor.DeviceName,
                   ["clientPlatform"] = SafeClientLogValue(ctx, "X-Client-Platform"),
                   ["clientVersion"] = SafeClientLogValue(ctx, "X-Client-Version"),
               }))
            await next(ctx);
    }

    private static string? SafeClientLogValue(HttpContext ctx, string headerName)
    {
        string value = ctx.Request.Headers[headerName].ToString();
        return value.Length == 0 ? null : new string(value.Where(character => !char.IsControl(character)).Take(64).ToArray());
    }
}

public static class ApiActor
{
    public static ActorContext From(HttpContext ctx)
    {
        string client = ctx.Request.Headers["X-Client-Id"].ToString();
        string raw = ctx.Request.Headers["X-Device-Name"].ToString();
        string device = "unknown";
        if (raw.Length > 0)
        {
            try { device = Uri.UnescapeDataString(raw); }
            catch (UriFormatException) { device = raw; }
            if (device.Length > 200) device = device[..200];
        }
        return new ActorContext(client.Length == 0 ? null : client, device, "client");
    }

    public static ActorContext Of(HttpContext ctx) => (ActorContext)ctx.Items["actor"]!;
}

/// <summary>Bearer authentication for everything under /api/v1 except /meta and /auth/login (Server API section 3.3).</summary>
public sealed class BearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IAuthenticator auth)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        string token = header[7..].Trim();
        if (token.Length == 0)
            return AuthenticateResult.NoResult();

        if (!await auth.ValidateAsync(token, Context.RequestAborted))
            return AuthenticateResult.Fail("Missing or invalid token");

        Context.Items["token"] = token;
        ClaimsIdentity identity = new([new Claim(ClaimTypes.NameIdentifier, "wsi")], Scheme.Name);
        ClaimsPrincipal principal = new(identity);
        AuthenticationTicket ticket = new(principal, Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties? properties) =>
        Problem.WriteAsync(Context, 401, ErrorCodes.Unauthorized, "Missing or invalid token", null);
}
