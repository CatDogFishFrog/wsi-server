using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Wsi.Domain;

/// <summary>Error codes of the Server API (section 14).</summary>
public static class ErrorCodes
{
    public const string BadRequest = "bad_request";
    public const string ValidationFailed = "validation_failed";
    public const string ChecksumMismatch = "checksum_mismatch";
    public const string Unauthorized = "unauthorized";
    public const string NotFound = "not_found";
    public const string ReferenceNotFound = "reference_not_found";
    public const string ThumbnailNotAvailable = "thumbnail_not_available";
    public const string Conflict = "conflict";
    public const string ResyncRequired = "resync_required";
    public const string ContractUnsupported = "contract_unsupported";
    public const string RateLimited = "rate_limited";
    public const string ServiceUnavailable = "service_unavailable";
    public const string InternalError = "internal_error";
    public const string NotImplemented = "not_implemented";
    public const string ImmutableField = "immutable_field";
    public const string ReadOnlyEntity = "read_only_entity";
    public const string WrongTrackingMode = "wrong_tracking_mode";
    public const string ItemRequired = "item_required";
    public const string DependencyFailed = "dependency_failed";
    public const string NotEmpty = "not_empty";
    public const string InUse = "in_use";
    public const string AlreadyExists = "already_exists";
    public const string PayloadTooLarge = "payload_too_large";
}

/// <summary>Business-level failure carrying a Server API error code.</summary>
public class DomainException : Exception
{
    public string Code { get; }
    public JsonObject? Details { get; }
    public DomainException(string code, string message, JsonObject? details = null) : base(message)
    {
        Code = code;
        Details = details;
    }

    public static DomainException Validation(string field, string error, string? message = null) =>
        new(ErrorCodes.ValidationFailed, message ?? $"Validation failed: {field}: {error}",
            new JsonObject { ["fieldErrors"] = new JsonObject { [field] = error } });
}

public static class Fmt
{
    public static string Ts(DateTime dt) =>
        dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string Date(DateTime dt) => dt.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryParseTs(string? s, out DateTime dt) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt);

    public static bool TryParseDate(string? s, out DateOnly d) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    public static string G(Guid g) => g.ToString("D");
}

public static class JsonX
{
    /// <summary>Serializer options that keep non-ASCII text readable (no \\uXXXX escapes).</summary>
    public static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string ToJson(this JsonNode node) => node.ToJsonString(Relaxed);

    public static string? Str(this JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out string? s) ? s : null;

    public static Guid? GuidOf(this JsonObject o, string key)
    {
        string? s = o.Str(key);
        return s != null && Guid.TryParse(s, out Guid g) ? g : null;
    }

    public static bool Bool(this JsonObject o, string key, bool def = false) =>
        o[key] is JsonValue v && v.TryGetValue<bool>(out bool b) ? b : def;

    public static long? Long(this JsonObject o, string key)
    {
        if (o[key] is not JsonValue v) return null;
        if (v.TryGetValue<long>(out long l)) return l;
        if (v.TryGetValue<int>(out int i)) return i;
        if (v.TryGetValue<double>(out double d) && d == Math.Floor(d)) return (long)d;
        return null;
    }

    public static decimal? Dec(this JsonObject o, string key)
    {
        string? s = o.Str(key);
        return s != null && Domain.Dec.TryParse(s, out decimal d, 18) ? d : null;
    }

    public static JsonObject? Obj(this JsonObject o, string key) => o[key] as JsonObject;
    public static JsonArray? Arr(this JsonObject o, string key) => o[key] as JsonArray;

    public static List<string> Strings(this JsonObject o, string key)
    {
        List<string> list = new();
        if (o[key] is JsonArray a)
            foreach (JsonNode? n in a)
                if (n is JsonValue v && v.TryGetValue<string>(out string? s))
                    list.Add(s);
        return list;
    }

    public static List<Guid> Guids(this JsonObject o, string key)
    {
        List<Guid> list = new();
        foreach (string s in o.Strings(key))
            if (Guid.TryParse(s, out Guid g)) list.Add(g);
        return list;
    }

    public static JsonNode? FromGuid(Guid? g) => g is null ? null : JsonValue.Create(Fmt.G(g.Value));

    public static JsonArray ArrayOf(IEnumerable<string> items)
    {
        JsonArray a = new();
        foreach (string i in items) a.Add(JsonValue.Create(i));
        return a;
    }

    public static JsonArray ArrayOf(IEnumerable<Guid> items) => ArrayOf(items.Select(Fmt.G));

    public static bool IsNull(this JsonNode? n) => n is null || n.GetValueKind() == JsonValueKind.Null;

    public static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    public static JsonObject Parse(string json) => (JsonObject)JsonNode.Parse(json)!;
}

/// <summary>Decimal values are transported as strings (Server API section 2.5).</summary>
public static class Dec
{
    private static readonly Regex Rx = new(@"^-?\d+(\.\d+)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool TryParse(string? s, out decimal d, int maxFraction = 6)
    {
        d = 0;
        if (s is null || !Rx.IsMatch(s)) return false;
        bool neg = s.StartsWith('-');
        string body = neg ? s[1..] : s;
        int dot = body.IndexOf('.');
        string intPart = dot < 0 ? body : body[..dot];
        string frac = dot < 0 ? "" : body[(dot + 1)..];
        if (intPart.TrimStart('0').Length > 18 || frac.Length > maxFraction) return false;
        return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out d);
    }

    /// <summary>Canonical text: no exponent, no trailing zeros.</summary>
    public static string Format(decimal d)
    {
        d /= 1.0000000000000000000000000000m;
        if (d == 0) return "0";
        return d.ToString(CultureInfo.InvariantCulture);
    }

    public static bool IsInteger(decimal d) => d == decimal.Truncate(d);

    /// <summary>Value in base units as double rounded to 12 significant digits (Server API section 7.4).</summary>
    public static double BaseValue(decimal amount, decimal factor)
    {
        double v;
        try { v = (double)(amount * factor); }
        catch (OverflowException) { v = (double)amount * (double)factor; }
        return Round12(v);
    }

    public static double Round12(double v) =>
        v == 0 || double.IsNaN(v) || double.IsInfinity(v)
            ? v
            : double.Parse(v.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}

public static class Ids
{
    /// <summary>Fixed namespace for server-derived deterministic identifiers (UUIDv5).</summary>
    public static readonly Guid Namespace = new("c0a1f4d2-6b1e-4c1a-9a55-5b7d2f1e8a10");

    public static Guid New() => Guid.CreateVersion7();

    public static Guid V5(string name) => V5(Namespace, name);

    public static Guid V5(Guid ns, string name)
    {
        byte[] nsBytes = ns.ToByteArray(bigEndian: true);
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        byte[] data = new byte[nsBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(nsBytes, 0, data, 0, nsBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, data, nsBytes.Length, nameBytes.Length);
        byte[] hash = SHA1.HashData(data);
        byte[] g = new byte[16];
        Array.Copy(hash, g, 16);
        g[6] = (byte)((g[6] & 0x0F) | 0x50);
        g[8] = (byte)((g[8] & 0x3F) | 0x80);
        return new Guid(g, bigEndian: true);
    }

    public static Guid StockEntry(Guid itemId, Guid? locationId) =>
        V5($"stockEntry:{Fmt.G(itemId)}:{(locationId is null ? "none" : Fmt.G(locationId.Value))}");

    public static Guid ProjectLine(Guid projectId, Guid itemId) =>
        V5($"projectLine:{Fmt.G(projectId)}:{Fmt.G(itemId)}");
}

public static class ShortCodes
{
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private static readonly Regex Qr = new(@"^WSI1:([LPI]):([0-9A-Z]{8})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Generate()
    {
        Span<byte> b = stackalloc byte[8];
        RandomNumberGenerator.Fill(b);
        StringBuilder sb = new(8);
        foreach (byte x in b) sb.Append(Alphabet[x & 31]);
        return sb.ToString();
    }

    public static string Human(string code) => code.Length == 8 ? code[..4] + "-" + code[4..] : code;

    /// <summary>Removes spaces/dashes, upper-cases, maps O to 0 and I/L to 1.</summary>
    public static string Normalize(string input)
    {
        StringBuilder sb = new();
        foreach (char ch in input.Trim().ToUpperInvariant())
        {
            if (ch is ' ' or '-') continue;
            sb.Append(ch switch { 'O' => '0', 'I' => '1', 'L' => '1', _ => ch });
        }
        return sb.ToString();
    }

    public static bool IsValidCode(string code) => code.Length == 8 && code.All(c => Alphabet.Contains(c));

    public static string QrContent(string kind, string code) => $"WSI1:{kind}:{code}";

    /// <summary>Recognises "WSI1:K:CODE" or a bare short code (Server API section 7.6). kind is null for bare codes.</summary>
    public static bool TryParseScan(string? text, out string? kind, out string code)
    {
        kind = null;
        code = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim().ToUpperInvariant();
        Match m = Qr.Match(t);
        if (m.Success)
        {
            kind = m.Groups[1].Value;
            code = m.Groups[2].Value;
            return true;
        }
        string n = Normalize(t);
        if (!IsValidCode(n)) return false;
        // bare code: only letters/digits with an optional single dash in the middle
        if (!Regex.IsMatch(t, @"^[0-9A-Z]{8}$") && !Regex.IsMatch(t, @"^[0-9A-Z]{4}-[0-9A-Z]{4}$")) return false;
        code = n;
        return true;
    }
}

/// <summary>Natural ordering (Server API section 2.8): case-insensitive, digit runs compared as numbers.</summary>
public sealed class NaturalComparer : IComparer<string?>
{
    public static readonly NaturalComparer Instance = new();

    public static string Key(string s) => s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        return CompareKeys(Key(x), Key(y));
    }

    public static int CompareKeys(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                ReadOnlySpan<char> na = a.AsSpan(si, i - si).TrimStart('0');
                ReadOnlySpan<char> nb = b.AsSpan(sj, j - sj).TrimStart('0');
                if (na.Length != nb.Length) return na.Length < nb.Length ? -1 : 1;
                int c = na.CompareTo(nb, StringComparison.Ordinal);
                if (c != 0) return c < 0 ? -1 : 1;
            }
            else
            {
                if (a[i] != b[j]) return a[i] < b[j] ? -1 : 1;
                i++;
                j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}

public static class EntityTypes
{
    public const string Category = "category", AttributeDef = "attributeDef", Dimension = "dimension",
        MeasureUnit = "measureUnit", Uom = "uom", Tag = "tag", Item = "item", Instance = "instance",
        Location = "location", StockEntry = "stockEntry", StockOperation = "stockOperation",
        Project = "project", ProjectLine = "projectLine", PurchaseLine = "purchaseLine",
        Attachment = "attachment", SavedView = "savedView";

    public static readonly string[] All =
    [
        Category, AttributeDef, Dimension, MeasureUnit, Uom, Tag, Item, Instance, Location,
        StockEntry, StockOperation, Project, ProjectLine, PurchaseLine, Attachment, SavedView
    ];

    /// <summary>Entities that are managed by the server only (Server API section 4.3).</summary>
    public static readonly HashSet<string> ReadOnly = [Dimension, MeasureUnit, StockEntry, StockOperation];

    public static bool IsKnown(string t) => All.Contains(t);
}

public sealed class Entity
{
    public required string Type { get; init; }
    public required Guid Id { get; init; }
    public long Rev { get; set; }
    public bool Deleted { get; set; }
    public bool Purged { get; set; }
    public bool TrashRoot { get; set; }
    public Guid? CascadeGroup { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletedDevice { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? ShortCode { get; set; }
    public JsonObject Data { get; set; } = new();

    public bool Live => !Deleted && !Purged;

    public Entity Clone() => new()
    {
        Type = Type, Id = Id, Rev = Rev, Deleted = Deleted, Purged = Purged, TrashRoot = TrashRoot,
        CascadeGroup = CascadeGroup, DeletedAt = DeletedAt, DeletedDevice = DeletedDevice,
        CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, ShortCode = ShortCode, Data = (JsonObject)Data.DeepClone()
    };

    /// <summary>Full entity state as seen by clients (common fields + data).</summary>
    public JsonObject ToSyncData()
    {
        JsonObject o = new()
        {
            ["id"] = Fmt.G(Id),
            ["rev"] = Rev,
            ["createdAt"] = Fmt.Ts(CreatedAt),
            ["updatedAt"] = Fmt.Ts(UpdatedAt),
        };
        foreach (KeyValuePair<string, JsonNode?> kv in Data) o[kv.Key] = kv.Value?.DeepClone();
        return o;
    }
}
