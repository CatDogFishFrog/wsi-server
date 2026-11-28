using System.Collections.Concurrent;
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
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly ITokenStore _tokens;
    private readonly byte[] _passwordHash;
    private readonly string _fingerprint;
    private readonly ConcurrentDictionary<string, Queue<DateTime>> _failures = new();
    private readonly IClock _clock;

    public SharedPasswordAuthenticator(ITokenStore tokens, WsiOptions options, IClock clock)
    {
        _tokens = tokens;
        _clock = clock;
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
            RegisterFailure(clientIp);
            throw new DomainException(ErrorCodes.Unauthorized, "Invalid password");
        }
        _failures.TryRemove(clientIp, out _);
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
        if (!_failures.TryGetValue(ip, out Queue<DateTime>? q)) return 0;
        lock (q)
        {
            DateTime now = _clock.UtcNow;
            while (q.Count > 0 && now - q.Peek() > Window) q.Dequeue();
            if (q.Count < MaxFailures) return 0;
            return Math.Max(1, (int)Math.Ceiling((Window - (now - q.Peek())).TotalSeconds));
        }
    }

    private void RegisterFailure(string ip)
    {
        Queue<DateTime> q = _failures.GetOrAdd(ip, _ => new Queue<DateTime>());
        lock (q) q.Enqueue(_clock.UtcNow);
    }
}
