using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Wsi.Domain;

namespace Wsi.Application;

public interface ITokenStore
{
    Task SaveAsync(string tokenHash, string passwordFingerprint, string? clientId, string? deviceName, CancellationToken ct);
    Task<bool> ExistsAsync(string tokenHash, string passwordFingerprint, CancellationToken ct);
    Task DeleteAsync(string tokenHash, CancellationToken ct);
    Task DeleteOutdatedAsync(string passwordFingerprint, CancellationToken ct);
}

/// <summary>Authentication port (X-3); v1 uses one shared password and opaque tokens.</summary>
public interface IAuthenticator
{
    Task<string> LoginAsync(string? password, string clientIp, string? clientId, string? deviceName, CancellationToken ct);
    Task<bool> ValidateAsync(string token, CancellationToken ct);
    Task LogoutAsync(string token, CancellationToken ct);
}

public sealed class SharedPasswordAuthenticator : IAuthenticator
{
    private const int MaxFailures = 5;
    private const int MaxTrackedIps = 10_000;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ITokenStore _tokens;
    private readonly byte[] _passwordHash;
    private readonly string _fingerprint;
    private readonly object _failuresLock = new();
    private readonly Dictionary<string, Queue<DateTime>> _failures = new(StringComparer.Ordinal);
    private readonly IClock _clock;
    private readonly Action<int> _onCapacityReached;

    public SharedPasswordAuthenticator(ITokenStore tokens, WsiOptions options, IClock clock, Action<int> onCapacityReached)
    {
        _tokens = tokens;
        _clock = clock;
        _onCapacityReached = onCapacityReached;
        _passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(options.AppPassword));
        _fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("wsi-password-v1:" + options.AppPassword)));
    }

    public string Fingerprint => _fingerprint;

    public async Task<string> LoginAsync(string? password, string clientIp, string? clientId, string? deviceName, CancellationToken ct)
    {
        int retry = RetryAfterSeconds(clientIp);
        if (retry > 0)
            throw new DomainException(ErrorCodes.RateLimited, "Too many failed login attempts",
                new JsonObject { ["retryAfterSeconds"] = retry });
        byte[] provided = SHA256.HashData(Encoding.UTF8.GetBytes(password ?? ""));
        if (!CryptographicOperations.FixedTimeEquals(provided, _passwordHash))
        {
            if (!RegisterFailure(clientIp))
                throw RateLimited((int)Window.TotalSeconds);
            throw new DomainException(ErrorCodes.Unauthorized, "Invalid password");
        }
        lock (_failuresLock) _failures.Remove(clientIp);
        string token = Base64Url(RandomNumberGenerator.GetBytes(32));
        await _tokens.SaveAsync(Hash(token), _fingerprint, clientId, deviceName, ct);
        return token;
    }

    public Task<bool> ValidateAsync(string token, CancellationToken ct) => _tokens.ExistsAsync(Hash(token), _fingerprint, ct);
    public Task LogoutAsync(string token, CancellationToken ct) => _tokens.DeleteAsync(Hash(token), ct);

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private int RetryAfterSeconds(string ip)
    {
        lock (_failuresLock)
        {
            DateTime now = _clock.UtcNow;
            PruneExpiredFailures(now);
            if (!_failures.TryGetValue(ip, out Queue<DateTime>? q)) return 0;
            if (q.Count < MaxFailures) return 0;
            return Math.Max(1, (int)Math.Ceiling((Window - (now - q.Peek())).TotalSeconds));
        }
    }

    private bool RegisterFailure(string ip)
    {
        bool capacityReached = false;
        lock (_failuresLock)
        {
            if (!_failures.TryGetValue(ip, out Queue<DateTime>? q))
            {
                if (_failures.Count >= MaxTrackedIps) return false;
                q = new Queue<DateTime>();
                _failures.Add(ip, q);
                capacityReached = _failures.Count == MaxTrackedIps;
            }
            q.Enqueue(_clock.UtcNow);
        }

        if (capacityReached)
            _onCapacityReached(MaxTrackedIps);
        return true;
    }

    private void PruneExpiredFailures(DateTime now)
    {
        List<string>? expiredIps = null;
        foreach ((string ip, Queue<DateTime> failures) in _failures)
        {
            while (failures.Count > 0 && now - failures.Peek() > Window) failures.Dequeue();
            if (failures.Count == 0) (expiredIps ??= []).Add(ip);
        }
        if (expiredIps is not null)
            foreach (string ip in expiredIps) _failures.Remove(ip);
    }

    private static DomainException RateLimited(int retryAfterSeconds) =>
        new(ErrorCodes.RateLimited, "Too many failed login attempts",
            new JsonObject { ["retryAfterSeconds"] = retryAfterSeconds });
}
