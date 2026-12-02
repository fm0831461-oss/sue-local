using Microsoft.Extensions.Caching.Memory;

namespace SchoolElections.Services;

public interface ILoginThrottle
{
    bool IsThrottled(string email, out long retryAfterSeconds);
    bool RecordFailure(string email, out long retryAfterSeconds);
    void Clear(string email);
}

public class LoginThrottle : ILoginThrottle
{
    private readonly IMemoryCache _cache;
    private readonly int _maxFailedAttempts;
    private readonly TimeSpan _lockoutWindow;

    private sealed class FailedAttemptState
    {
        public int Count;
        public DateTimeOffset ExpiresAt;
    }

    public LoginThrottle(IMemoryCache cache, IConfiguration config)
    {
        _cache = cache;
        _maxFailedAttempts = Math.Max(1, config.GetValue<int?>("RateLimiting:LoginMaxFailedAttempts") ?? 5);
        var lockoutMinutes = Math.Max(1, config.GetValue<int?>("RateLimiting:LoginLockoutMinutes") ?? 15);
        _lockoutWindow = TimeSpan.FromMinutes(lockoutMinutes);
    }

    private static string KeyFor(string email) => $"login-fail:{email.Trim().ToLowerInvariant()}";

    public bool IsThrottled(string email, out long retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        var key = KeyFor(email);
        if (!_cache.TryGetValue(key, out FailedAttemptState? state) || state == null)
            return false;

        lock (state)
        {
            if (state.ExpiresAt <= DateTimeOffset.UtcNow)
            {
                _cache.Remove(key);
                return false;
            }
            if (state.Count < _maxFailedAttempts) return false;
            retryAfterSeconds = Math.Max(1, (long)Math.Ceiling((state.ExpiresAt - DateTimeOffset.UtcNow).TotalSeconds));
            return true;
        }
    }

    public bool RecordFailure(string email, out long retryAfterSeconds)
    {
        var key = KeyFor(email);
        var now = DateTimeOffset.UtcNow;
        var state = _cache.GetOrCreate(key, entry =>
        {
            var expiresAt = now.Add(_lockoutWindow);
            entry.AbsoluteExpiration = expiresAt;
            return new FailedAttemptState { Count = 0, ExpiresAt = expiresAt };
        })!;

        lock (state)
        {
            if (state.ExpiresAt <= now)
            {
                state.Count = 0;
                state.ExpiresAt = now.Add(_lockoutWindow);
                _cache.Set(key, state, state.ExpiresAt);
            }
            state.Count++;
            // Allow up to _maxFailedAttempts failed 401 responses; throttle subsequent attempts.
            if (state.Count > _maxFailedAttempts)
            {
                retryAfterSeconds = Math.Max(1, (long)Math.Ceiling((state.ExpiresAt - now).TotalSeconds));
                return true;
            }
        }

        retryAfterSeconds = 0;
        return false;
    }

    public void Clear(string email)
    {
        _cache.Remove(KeyFor(email));
    }
}
