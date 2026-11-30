namespace Wsi.Infrastructure;

/// <summary>
/// Resolves an IANA or Windows time-zone ID the same way everywhere (config validation and the backup scheduler).
/// Windows hosts without a recent ICU do not know "Europe/Kyiv", so it falls back to "FLE Standard Time".
/// </summary>
public static class TimeZoneResolver
{
    public static bool TryResolve(string timeZoneId, out TimeZoneInfo timeZone)
    {
        if (TryFind(timeZoneId, out timeZone))
            return true;

        // Europe/Kyiv (new IANA name) and Europe/Kiev (old alias) are the same zone.
        if (string.Equals(timeZoneId, "Europe/Kyiv", StringComparison.OrdinalIgnoreCase)
            && (TryFind("Europe/Kiev", out timeZone) || TryFind("FLE Standard Time", out timeZone)))
            return true;
        if (string.Equals(timeZoneId, "Europe/Kiev", StringComparison.OrdinalIgnoreCase)
            && (TryFind("Europe/Kyiv", out timeZone) || TryFind("FLE Standard Time", out timeZone)))
            return true;

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZoneId, out string? windowsId)
            && windowsId is not null && TryFind(windowsId, out timeZone))
            return true;

        timeZone = TimeZoneInfo.Utc;
        return false;
    }

    public static TimeZoneInfo Resolve(string timeZoneId) =>
        TryResolve(timeZoneId, out TimeZoneInfo tz)
            ? tz
            : throw new TimeZoneNotFoundException($"Time zone '{timeZoneId}' was not found on this host.");

    private static bool TryFind(string id, out TimeZoneInfo timeZone)
    {
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            timeZone = TimeZoneInfo.Utc;
            return false;
        }
    }
}
