using System.Text.RegularExpressions;
using Wsi.Infrastructure;

namespace Wsi.Api;

public sealed record WsiConfigKey(string Key, string? DefaultValue, string Description);

public sealed class ConfigurationException(IReadOnlyList<string> errors) : Exception("Configuration validation failed")
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

public sealed class DatabaseUnavailableException(string message) : Exception(message);

public static class WsiConfigValidator
{
    public static IReadOnlyList<WsiConfigKey> KnownKeys { get; } =
    [
        new("APP_PASSWORD", null, "Shared application password; required"),
        new("POSTGRES_PASSWORD", null, "PostgreSQL password; required"),
        new("POSTGRES_USER", "wsi", "PostgreSQL user"),
        new("POSTGRES_DB", "wsi", "PostgreSQL database name"),
        new("DB_HOST", "db", "PostgreSQL host"),
        new("DB_PORT", "5432", "PostgreSQL port, 1-65535"),
        new("HTTP_PORT", "9992", "API HTTP port, 1-65535"),
        new("TZ", "Europe/Kyiv", "IANA or system time-zone ID"),
        new("DEFAULT_CURRENCY", "UAH", "Three uppercase currency letters"),
        new("TRASH_RETENTION_DAYS", "30", "Trash retention in days, 1-3650"),
        new("MAX_UPLOAD_BYTES", "0", "Maximum upload bytes; 0 disables the limit"),
        new("BACKUP_CRON", "0 3 * * *", "Five-field backup cron expression"),
        new("BACKUP_KEEP", "14", "Number of scheduled backups to keep, at least 1"),
        new("LOG_LEVEL", "Information", "Trace, Debug, Information, Warning, Error, or Critical"),
        new("TLS_CERT_PATH", null, "Certificate PEM path; must accompany TLS_KEY_PATH"),
        new("TLS_KEY_PATH", null, "Private-key PEM path; must accompany TLS_CERT_PATH"),
        new("APP_UID", "1000", "Container application UID, integer at least 0"),
        new("APP_GID", "1000", "Container application GID, integer at least 0"),
        new("FILES_DIR", "/data/files", "Directory for application files"),
        new("BACKUPS_DIR", "/data/backups", "Directory for database backups"),
        new("PG_DUMP_PATH", "pg_dump", "Path or name of pg_dump executable"),
        new("DB_STARTUP_TIMEOUT_SECONDS", "60", "Database startup timeout, 1-600 seconds"),
    ];

    public static IReadOnlyList<string> Validate(IReadOnlyDictionary<string, string?> config)
    {
        List<string> errors = [];

        Require(config, "APP_PASSWORD", errors);
        Require(config, "POSTGRES_PASSWORD", errors);
        ValidateNonEmpty(config, "POSTGRES_USER", "wsi", "expected a non-empty PostgreSQL user", errors);
        ValidateNonEmpty(config, "POSTGRES_DB", "wsi", "expected a non-empty PostgreSQL database name", errors);
        ValidateNonEmpty(config, "FILES_DIR", "/data/files", "expected a non-empty writable directory path", errors);
        ValidateNonEmpty(config, "BACKUPS_DIR", "/data/backups", "expected a non-empty writable directory path", errors);
        ValidateNonEmpty(config, "PG_DUMP_PATH", "pg_dump", "expected a non-empty executable path or command name", errors);
        string pgDumpPath = Get(config, "PG_DUMP_PATH", "pg_dump");
        if ((Path.IsPathRooted(pgDumpPath) || pgDumpPath.Contains(Path.DirectorySeparatorChar)
                || pgDumpPath.Contains(Path.AltDirectorySeparatorChar))
            && !IsExecutableFile(pgDumpPath))
        {
            errors.Add($"PG_DUMP_PATH='{pgDumpPath}': expected an existing executable file or a command name available on PATH");
        }

        ValidatePort(config, "DB_PORT", "5432", errors);
        ValidatePort(config, "HTTP_PORT", "9992", errors);

        string tz = Get(config, "TZ", "Europe/Kyiv");
        if (!CanResolveTimeZone(tz))
            errors.Add($"TZ='{tz}': expected a system time-zone ID available on this host");

        string currency = Get(config, "DEFAULT_CURRENCY", "UAH");
        if (!Regex.IsMatch(currency, "^[A-Z]{3}$", RegexOptions.CultureInvariant))
            errors.Add($"DEFAULT_CURRENCY='{currency}': expected format ^[A-Z]{{3}}$");

        ValidateIntRange(config, "TRASH_RETENTION_DAYS", "30", 1, 3650, errors);
        ValidateIntRange(config, "MAX_UPLOAD_BYTES", "0", 0, null, errors);
        ValidateIntRange(config, "BACKUP_KEEP", "14", 1, null, errors);
        ValidateIntRange(config, "DB_STARTUP_TIMEOUT_SECONDS", "60", 1, 600, errors);
        ValidateIntRange(config, "APP_UID", "1000", 0, null, errors);
        ValidateIntRange(config, "APP_GID", "1000", 0, null, errors);

        string cron = Get(config, "BACKUP_CRON", "0 3 * * *");
        try { CronExpression.Parse(cron); }
        catch (FormatException ex)
        {
            errors.Add($"BACKUP_CRON='{cron}': expected a valid five-field cron expression; {ex.Message}");
        }

        string logLevel = Get(config, "LOG_LEVEL", "Information");
        string[] levels = ["Trace", "Debug", "Information", "Warning", "Error", "Critical"];
        if (!levels.Contains(logLevel, StringComparer.OrdinalIgnoreCase))
            errors.Add($"LOG_LEVEL='{logLevel}': expected one of Trace, Debug, Information, Warning, Error, Critical");

        string cert = GetNullable(config, "TLS_CERT_PATH");
        string key = GetNullable(config, "TLS_KEY_PATH");
        if (string.IsNullOrEmpty(cert) != string.IsNullOrEmpty(key))
        {
            errors.Add($"TLS_CERT_PATH='{cert}', TLS_KEY_PATH='{key}': expected both paths or neither; both must be supplied together");
        }
        else if (!string.IsNullOrEmpty(cert) && !string.IsNullOrEmpty(key))
        {
            if (!File.Exists(cert))
                errors.Add($"TLS_CERT_PATH='{cert}': expected an existing certificate file");
            if (!File.Exists(key))
                errors.Add($"TLS_KEY_PATH='{key}': expected an existing private-key file");
        }

        return errors;
    }

    private static void Require(IReadOnlyDictionary<string, string?> config, string key, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(config.GetValueOrDefault(key)))
            errors.Add($"{key}: expected a non-empty value");
    }

    private static void ValidateNonEmpty(IReadOnlyDictionary<string, string?> config, string key, string defaultValue,
        string expected, List<string> errors)
    {
        if (config.TryGetValue(key, out string? raw) && string.IsNullOrWhiteSpace(raw))
            errors.Add($"{key}='{raw}': {expected}");
    }

    private static bool IsExecutableFile(string path)
    {
        if (!File.Exists(path))
            return false;
        if (OperatingSystem.IsWindows())
            return Path.GetExtension(path) is ".exe" or ".com" or ".bat" or ".cmd";

        try
        {
            UnixFileMode mode = File.GetUnixFileMode(path);
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static void ValidatePort(IReadOnlyDictionary<string, string?> config, string key, string defaultValue,
        List<string> errors)
    {
        ValidateIntRange(config, key, defaultValue, 1, 65535, errors);
    }

    private static void ValidateIntRange(IReadOnlyDictionary<string, string?> config, string key, string defaultValue,
        int minimum, int? maximum, List<string> errors)
    {
        string value = Get(config, key, defaultValue);
        if (!int.TryParse(value, out int number) || number < minimum || (maximum.HasValue && number > maximum.Value))
        {
            string range = maximum.HasValue ? $"{minimum}-{maximum.Value}" : $">={minimum}";
            errors.Add($"{key}='{value}': expected an integer in range {range}");
        }
    }

    private static string Get(IReadOnlyDictionary<string, string?> config, string key, string defaultValue) =>
        config.TryGetValue(key, out string? value) ? value ?? string.Empty : defaultValue;

    private static string GetNullable(IReadOnlyDictionary<string, string?> config, string key) =>
        config.GetValueOrDefault(key)?.Trim() ?? string.Empty;

    private static bool CanResolveTimeZone(string timeZoneId) => TimeZoneResolver.TryResolve(timeZoneId, out _);
}
