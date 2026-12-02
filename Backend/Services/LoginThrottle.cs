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

    // IMemoryCache.GetOrCreate is not atomic: concurrent first failures for one account could each create their own
    // state and lose counts. Every read-modify-write of the per-account state happens under this lock (login
    // failures are rare and the critical section is tiny, so one lock is enough).
    private readonly object _sync = new();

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
        lock (_sync)
        {
            if (!_cache.TryGetValue(key, out FailedAttemptState? state) || state == null)
                return false;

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
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            if (!_cache.TryGetValue(key, out FailedAttemptState? state) || state == null || state.ExpiresAt <= now)
            {
                state = new FailedAttemptState { Count = 0, ExpiresAt = now.Add(_lockoutWindow) };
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
        lock (_sync)
        {
            _cache.Remove(KeyFor(email));
        }
    }
}
