using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Wsi.Api;
using Wsi.Application;
using Xunit;

namespace Wsi.Tests;

public sealed class ConfigurationTests
{
    [Fact]
    public void Missing_optional_values_use_documented_defaults()
    {
        string root = Path.Combine(Path.GetTempPath(), $"wsi-config-{Guid.NewGuid():N}");
        Dictionary<string, string?> config = new()
        {
            ["APP_PASSWORD"] = "test-password",
            ["POSTGRES_PASSWORD"] = "test-db-password",
            ["FILES_DIR"] = Path.Combine(root, "files"),
            ["BACKUPS_DIR"] = Path.Combine(root, "backups"),
        };

        ConfigurationManager cfg = new();
        cfg.AddInMemoryCollection(config);
        WsiOptions options = WsiHost.LoadOptions(cfg);
        string connectionString = WsiHost.BuildConnectionString(cfg);

        Assert.Equal("UAH", options.DefaultCurrency);
        Assert.Equal(30, options.TrashRetentionDays);
        Assert.Equal(0, options.MaxUploadBytes);
        Assert.Equal("0 3 * * *", options.BackupCron);
        Assert.Equal(14, options.BackupKeep);
        Assert.Equal("Europe/Kyiv", options.TimeZone);
        Assert.Equal(Path.Combine(root, "files"), options.FilesDir);
        Assert.Equal(Path.Combine(root, "backups"), options.BackupsDir);
        Assert.Contains("Host=db", connectionString, StringComparison.OrdinalIgnoreCase);
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void Valid_values_are_accepted()
    {
        IReadOnlyList<string> errors = WsiConfigValidator.Validate(ValidConfig());

        Assert.Empty(errors);
    }

    [Fact]
    public void Missing_required_values_are_reported()
    {
        IReadOnlyList<string> errors = WsiConfigValidator.Validate(new Dictionary<string, string?>());

        Assert.Contains(errors, error => error.Contains("APP_PASSWORD", StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("POSTGRES_PASSWORD", StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Known_keys_expose_documented_defaults()
    {
        Dictionary<string, string?> defaults = WsiConfigValidator.KnownKeys
            .ToDictionary(key => key.Key, key => key.DefaultValue, StringComparer.Ordinal);

        Assert.Null(defaults["APP_PASSWORD"]);
        Assert.Null(defaults["POSTGRES_PASSWORD"]);
        Assert.Equal("wsi", defaults["POSTGRES_USER"]);
        Assert.Equal("wsi", defaults["POSTGRES_DB"]);
        Assert.Equal("db", defaults["DB_HOST"]);
        Assert.Equal("5432", defaults["DB_PORT"]);
        Assert.Equal("Europe/Kyiv", defaults["TZ"]);
        Assert.Equal("UAH", defaults["DEFAULT_CURRENCY"]);
        Assert.Equal("30", defaults["TRASH_RETENTION_DAYS"]);
        Assert.Equal("0", defaults["MAX_UPLOAD_BYTES"]);
        Assert.Equal("0 3 * * *", defaults["BACKUP_CRON"]);
        Assert.Equal("14", defaults["BACKUP_KEEP"]);
        Assert.Equal("Information", defaults["LOG_LEVEL"]);
        Assert.Equal("1000", defaults["APP_UID"]);
        Assert.Equal("1000", defaults["APP_GID"]);
        Assert.Equal("/data/files", defaults["FILES_DIR"]);
        Assert.Equal("/data/backups", defaults["BACKUPS_DIR"]);
        Assert.Equal("pg_dump", defaults["PG_DUMP_PATH"]);
        Assert.Equal("60", defaults["DB_STARTUP_TIMEOUT_SECONDS"]);
    }

    [Theory]
    [InlineData("TRASH_RETENTION_DAYS", "0", "TRASH_RETENTION_DAYS")]
    [InlineData("BACKUP_KEEP", "-1", "BACKUP_KEEP")]
    [InlineData("MAX_UPLOAD_BYTES", "-1", "MAX_UPLOAD_BYTES")]
    [InlineData("BACKUP_CRON", "not a cron", "BACKUP_CRON")]
    [InlineData("TZ", "Mars/Unknown", "TZ")]
    [InlineData("DEFAULT_CURRENCY", "uah", "DEFAULT_CURRENCY")]
    [InlineData("HTTP_PORT", "70000", "HTTP_PORT")]
    [InlineData("DB_PORT", "0", "DB_PORT")]
    [InlineData("LOG_LEVEL", "Verbose", "LOG_LEVEL")]
    [InlineData("DB_STARTUP_TIMEOUT_SECONDS", "601", "DB_STARTUP_TIMEOUT_SECONDS")]
    [InlineData("PG_DUMP_PATH", "", "PG_DUMP_PATH")]
    [InlineData("FILES_DIR", "", "FILES_DIR")]
    [InlineData("BACKUPS_DIR", "", "BACKUPS_DIR")]
    public void Invalid_value_returns_named_error(string key, string value, string expectedName)
    {
        Dictionary<string, string?> config = ValidConfig();
        config[key] = value;

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Contains(errors, error => error.Contains(expectedName, StringComparison.Ordinal)
            && error.Contains(value, StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Blank_optional_value_is_not_treated_as_missing()
    {
        Dictionary<string, string?> config = ValidConfig();
        config["BACKUP_KEEP"] = "";

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Contains(errors, error => error.Contains("BACKUP_KEEP", StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Pg_dump_path_must_name_an_existing_executable_file()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"missing-pg-dump-{Guid.NewGuid():N}.exe");
        Dictionary<string, string?> config = ValidConfig();
        config["PG_DUMP_PATH"] = missingPath;

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Contains(errors, error => error.Contains("PG_DUMP_PATH", StringComparison.Ordinal)
            && error.Contains(missingPath, StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Pg_dump_path_accepts_an_existing_executable_file()
    {
        Dictionary<string, string?> config = ValidConfig();
        config["PG_DUMP_PATH"] = Environment.ProcessPath!;

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Empty(errors);
    }

    [Fact]
    public void Multiple_errors_are_all_returned()
    {
        Dictionary<string, string?> config = ValidConfig();
        config["TRASH_RETENTION_DAYS"] = "0";
        config["BACKUP_KEEP"] = "-1";

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, error => error.Contains("TRASH_RETENTION_DAYS", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("BACKUP_KEEP", StringComparison.Ordinal));
    }

    [Fact]
    public void EnvExample_matches_validator_known_keys()
    {
        string? envExample = FindWorkspaceFile(".env.example");
        Assert.False(string.IsNullOrWhiteSpace(envExample), "Could not find .env.example");

        HashSet<string> envKeys = File.ReadAllLines(envExample!)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && line.Contains('=', StringComparison.Ordinal))
            .Select(line => line[..line.IndexOf('=', StringComparison.Ordinal)])
            .ToHashSet(StringComparer.Ordinal);

        HashSet<string> knownKeys = WsiConfigValidator.KnownKeys
            .Select(key => key.Key)
            .Concat(["APP_UID", "APP_GID", "HTTP_PORT"])
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(knownKeys.Order().ToArray(), envKeys.Order().ToArray());
    }

    [Theory]
    [InlineData("FILES_DIR")]
    [InlineData("BACKUPS_DIR")]
    public void Data_directory_must_be_writable_directory(string key)
    {
        string notDirectory = Path.Combine(Path.GetTempPath(), $"wsi-config-{Guid.NewGuid():N}.txt");
        File.WriteAllText(notDirectory, "not a directory");
        try
        {
            ConfigurationManager cfg = new();
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["APP_PASSWORD"] = "test-password",
                ["POSTGRES_PASSWORD"] = "test-db-password",
                [key] = notDirectory,
            });

            ConfigurationException exception = Assert.Throws<ConfigurationException>(() => WsiHost.LoadOptions(cfg));

            Assert.Contains(exception.Errors, error => error.Contains(key, StringComparison.Ordinal)
                && error.Contains(notDirectory, StringComparison.Ordinal)
                && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            File.Delete(notDirectory);
        }
    }

    [Fact]
    public async Task Closed_database_port_times_out_with_database_exit_error()
    {
        Dictionary<string, string?> config = ValidConfig();
        config["DB_HOST"] = "127.0.0.1";
        config["DB_PORT"] = "1";
        config["DB_STARTUP_TIMEOUT_SECONDS"] = "3";

        DatabaseUnavailableException exception = await Assert.ThrowsAsync<DatabaseUnavailableException>(
            () => WsiHost.WaitForDatabaseAsync(config));

        Assert.Contains("127.0.0.1", exception.Message, StringComparison.Ordinal);
        Assert.Contains("1", exception.Message, StringComparison.Ordinal);
        Assert.Contains("3", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Tls_paths_must_be_complete_and_existing()
    {
        Dictionary<string, string?> config = ValidConfig();
        config["TLS_CERT_PATH"] = "/missing/cert.pem";

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Contains(errors, error => error.Contains("TLS_CERT_PATH", StringComparison.Ordinal)
            && error.Contains("/missing/cert.pem", StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Tls_paths_accept_an_existing_pair()
    {
        string root = Path.Combine(Path.GetTempPath(), $"wsi-tls-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string certificate = Path.Combine(root, "cert.pem");
        string key = Path.Combine(root, "key.pem");
        File.WriteAllText(certificate, "certificate");
        File.WriteAllText(key, "private key");
        Dictionary<string, string?> config = ValidConfig();
        config["TLS_CERT_PATH"] = certificate;
        config["TLS_KEY_PATH"] = key;

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Empty(errors);
        Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void LoadOptions_throws_one_exception_with_all_configuration_errors()
    {
        ConfigurationManager cfg = new();
        cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APP_PASSWORD"] = "test-password",
            ["POSTGRES_PASSWORD"] = "test-db-password",
            ["TRASH_RETENTION_DAYS"] = "0",
            ["BACKUP_KEEP"] = "-1",
        });

        ConfigurationException exception = Assert.Throws<ConfigurationException>(() => WsiHost.LoadOptions(cfg));

        Assert.Equal(2, exception.Errors.Count);
        Assert.Contains(exception.Errors, error => error.Contains("TRASH_RETENTION_DAYS", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, error => error.Contains("BACKUP_KEEP", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("APP_PASSWORD", "", "APP_PASSWORD")]
    [InlineData("POSTGRES_PASSWORD", "", "POSTGRES_PASSWORD")]
    [InlineData("POSTGRES_USER", "", "POSTGRES_USER")]
    [InlineData("POSTGRES_DB", "", "POSTGRES_DB")]
    [InlineData("APP_UID", "-1", "APP_UID")]
    [InlineData("APP_GID", "-1", "APP_GID")]
    public void Required_or_non_negative_values_are_validated(string key, string value, string expectedName)
    {
        Dictionary<string, string?> config = ValidConfig();
        config[key] = value;

        IReadOnlyList<string> errors = WsiConfigValidator.Validate(config);

        Assert.Contains(errors, error => error.Contains(expectedName, StringComparison.Ordinal)
            && error.Contains("expected", StringComparison.OrdinalIgnoreCase)
            && (key is "APP_PASSWORD" or "POSTGRES_PASSWORD"
                || error.Contains($"'{value}'", StringComparison.Ordinal)));
    }

    private static string? FindWorkspaceFile(string relativeName)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, relativeName);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        return null;
    }

    private static Dictionary<string, string?> ValidConfig() => new()
    {
        ["APP_PASSWORD"] = "test-password",
        ["POSTGRES_PASSWORD"] = "test-db-password",
        ["POSTGRES_USER"] = "wsi",
        ["POSTGRES_DB"] = "wsi",
        ["DB_HOST"] = "db",
        ["DB_PORT"] = "5432",
        ["HTTP_PORT"] = "9992",
        ["TZ"] = "Europe/Kyiv",
        ["DEFAULT_CURRENCY"] = "UAH",
        ["TRASH_RETENTION_DAYS"] = "30",
        ["MAX_UPLOAD_BYTES"] = "0",
        ["BACKUP_CRON"] = "0 3 * * *",
        ["BACKUP_KEEP"] = "14",
        ["LOG_LEVEL"] = "Information",
        ["APP_UID"] = "1000",
        ["APP_GID"] = "1000",
        ["FILES_DIR"] = "/data/files",
        ["BACKUPS_DIR"] = "/data/backups",
        ["PG_DUMP_PATH"] = "pg_dump",
        ["DB_STARTUP_TIMEOUT_SECONDS"] = "60",
    };

    [Fact]
    public void ToolLocator_uses_configured_pg_dump_path()
    {
        string oldDump = Environment.GetEnvironmentVariable("PG_DUMP_PATH")!;
        string oldRestore = Environment.GetEnvironmentVariable("PG_RESTORE_PATH")!;
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "pg_dump-test.exe");
            File.WriteAllText(path, "test executable marker");
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", path);
            Assert.Equal(Path.GetFullPath(path), ToolLocator.Require("pg_dump"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", oldDump);
            Environment.SetEnvironmentVariable("PG_RESTORE_PATH", oldRestore);
        }
    }

    [Fact]
    public void ToolLocator_prefers_pg_restore_next_to_configured_pg_dump_before_path()
    {
        string oldDump = Environment.GetEnvironmentVariable("PG_DUMP_PATH")!;
        string oldRestore = Environment.GetEnvironmentVariable("PG_RESTORE_PATH")!;
        string oldPath = Environment.GetEnvironmentVariable("PATH")!;
        string dir = Path.Combine(Path.GetTempPath(), "wsi-tools-" + Guid.NewGuid().ToString("N"));
        string dumpDir = Path.Combine(dir, "dump");
        string pathDir = Path.Combine(dir, "path");
        Directory.CreateDirectory(dumpDir);
        Directory.CreateDirectory(pathDir);
        string siblingRestore = Path.Combine(dumpDir, "pg_restore.exe");
        string pathRestore = Path.Combine(pathDir, "pg_restore.exe");
        try
        {
            File.WriteAllText(Path.Combine(dumpDir, "pg_dump.exe"), "test executable marker");
            File.WriteAllText(siblingRestore, "sibling restore marker");
            File.WriteAllText(pathRestore, "PATH restore marker");
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", Path.Combine(dumpDir, "pg_dump.exe"));
            Environment.SetEnvironmentVariable("PG_RESTORE_PATH", null);
            Environment.SetEnvironmentVariable("PATH", pathDir);

            Assert.Equal(Path.GetFullPath(siblingRestore), ToolLocator.Require("pg_restore"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", oldDump);
            Environment.SetEnvironmentVariable("PG_RESTORE_PATH", oldRestore);
            Environment.SetEnvironmentVariable("PATH", oldPath);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ToolLocator_uses_postgres_from_docker()
    {
        string oldDump = Environment.GetEnvironmentVariable("PG_DUMP_PATH")!;
        try
        {
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", null);
            string tool = ToolLocator.Require("pg_dump");
            Assert.EndsWith("pg_dump.exe", tool, StringComparison.OrdinalIgnoreCase);

            ProcessStartInfo psi = new(tool, "--version") { RedirectStandardOutput = true, UseShellExecute = false };
            using Process process = Process.Start(psi)!;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("PostgreSQL", output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", oldDump);
        }
    }

    [Fact]
    public void ToolLocator_fails_with_exact_pg_dump_instruction()
    {
        string oldDump = Environment.GetEnvironmentVariable("PG_DUMP_PATH")!;
        string oldPath = Environment.GetEnvironmentVariable("PATH")!;
        string oldDisable = Environment.GetEnvironmentVariable("WSI_TEST_DISABLE_DOCKER_TOOLS")!;
        try
        {
            Environment.SetEnvironmentVariable("WSI_TEST_DISABLE_DOCKER_TOOLS", "1");
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", Path.Combine(Path.GetTempPath(), "missing-pg-dump.exe"));
            Environment.SetEnvironmentVariable("PATH", "");
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => ToolLocator.Require("pg_dump"));
            Assert.Equal("pg_dump not found: install PostgreSQL 17 client tools or set PG_DUMP_PATH (see docs/DEVELOPMENT.md)", error.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PG_DUMP_PATH", oldDump);
            Environment.SetEnvironmentVariable("PATH", oldPath);
            Environment.SetEnvironmentVariable("WSI_TEST_DISABLE_DOCKER_TOOLS", oldDisable);
        }
    }
}
