using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net.Sockets;
using Wsi.Api;
using Xunit;

namespace Wsi.Tests;

public sealed class HealthDatabaseTests : IAsyncLifetime
{
    private WebApplication? _app;
    private string _admin = "";
    private string _database = "";
    private string _directory = "";
    private bool _started;

    public string BaseUrl { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        _admin = TestDatabase.AdminConnectionString();
        _database = "wsi_health_test_" + Guid.NewGuid().ToString("N")[..12];
        await using (NpgsqlConnection connection = new(_admin))
        {
            await TestDatabase.OpenAsync(connection);
            await using NpgsqlCommand command = new($"CREATE DATABASE {QuoteIdentifier(_database)}", connection);
            await command.ExecuteNonQueryAsync();
        }

        string connectionString = new NpgsqlConnectionStringBuilder(_admin) { Database = _database }.ConnectionString;
        _directory = Path.Combine(Path.GetTempPath(), _database);
        _app = WsiHost.Build([], new Dictionary<string, string?>
        {
            ["DB_CONNECTION_STRING"] = connectionString,
            ["APP_PASSWORD"] = "health-test-password",
            ["POSTGRES_PASSWORD"] = "postgres",
            ["FILES_DIR"] = Path.Combine(_directory, "files"),
            ["BACKUPS_DIR"] = Path.Combine(_directory, "backups"),
            ["HTTP_PORT"] = ReserveTcpPort().ToString(),
            ["BACKUP_CRON"] = "0 0 31 2 *",
            ["LOG_LEVEL"] = "Warning",
        });
        await _app.StartAsync();
        _started = true;
        string address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        BaseUrl = address.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost").TrimEnd('/');
    }

    [Fact]
    public async Task Health_returns_problem_503_when_database_connections_are_disabled_then_recovers()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        using HttpClient http = new() { BaseAddress = new Uri(BaseUrl), Timeout = TimeSpan.FromSeconds(5) };
        using HttpResponseMessage healthy = await http.GetAsync("/healthz", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
        Assert.Equal("ok", (JsonNode.Parse(await healthy.Content.ReadAsStringAsync(cancellationToken))!)["status"]!.GetValue<string>());

        await SetDatabaseConnectionsAllowedAsync(false, cancellationToken);
        try
        {
            await TerminateDatabaseSessionsAsync(cancellationToken);
            using HttpResponseMessage unavailable = await http.GetAsync("/healthz", cancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.Equal("application/problem+json", unavailable.Content.Headers.ContentType!.MediaType);
            JsonNode problem = JsonNode.Parse(await unavailable.Content.ReadAsStringAsync(cancellationToken))!;
            Assert.Equal("service_unavailable", problem["code"]!.GetValue<string>());
        }
        finally
        {
            await SetDatabaseConnectionsAllowedAsync(true, CancellationToken.None);
        }

        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            using HttpResponseMessage recovered = await http.GetAsync("/healthz", cancellationToken);
            if (recovered.StatusCode == HttpStatusCode.OK)
            {
                JsonNode body = JsonNode.Parse(await recovered.Content.ReadAsStringAsync(cancellationToken))!;
                Assert.Equal("ok", body["status"]!.GetValue<string>());
                return;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }

        Assert.Fail("/healthz did not recover to 200 within 5 seconds after database connections were restored");
    }

    private async Task SetDatabaseConnectionsAllowedAsync(bool allowed, CancellationToken cancellationToken = default)
    {
        string identifier = QuoteIdentifier(_database);
        await using NpgsqlConnection connection = new(_admin);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand command = new($"ALTER DATABASE {identifier} WITH ALLOW_CONNECTIONS {(allowed ? "true" : "false")}", connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task TerminateDatabaseSessionsAsync(CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = new(_admin);
        await connection.OpenAsync(cancellationToken);
        await using NpgsqlCommand command = new(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @database AND pid <> pg_backend_pid()",
            connection);
        command.Parameters.AddWithValue("database", _database);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string QuoteIdentifier(string identifier) => new NpgsqlCommandBuilder().QuoteIdentifier(identifier);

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
            try
            {
                if (_started) await _app.StopAsync();
            }
            finally
            {
                await _app.DisposeAsync();
            }
        }

        if (_database.Length > 0)
        {
            await SetDatabaseConnectionsAllowedAsync(true);
            await using NpgsqlConnection connection = new(_admin);
            await connection.OpenAsync();
            await using NpgsqlCommand command = new($"DROP DATABASE IF EXISTS {QuoteIdentifier(_database)} WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }

        if (_directory.Length > 0 && Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}