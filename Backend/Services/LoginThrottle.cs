using Microsoft.Extensions.Caching.Memory;

namespace SchoolElections.Services;

// One admitted login attempt. Exactly one outcome: Succeeded() clears the account, Failed() keeps the slot as a
// counted failure; disposing without an outcome (e.g. the check threw) frees the slot without counting.
public interface ILoginAttempt : IDisposable
{
    void Succeeded();
    void Failed();
}

public interface ILoginThrottle
{
    // Atomically reserves a slot for one password check: in-flight attempts and recorded failures together may not
    // exceed the limit, so parallel requests can't run more checks than the limit allows. Null = throttled.
    ILoginAttempt? TryBeginAttempt(string email, out long retryAfterSeconds);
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
    // state and lose counts. Every read-modify-write of the per-account state happens under this lock (the critical
    // sections are tiny, so one lock is enough).
    private readonly object _sync = new();

    // Recorded failures live in the cache and expire with the failure window. Password checks that are still running
    // are counted separately, never expire, and are only removed when the last one ends, so neither a success
    // (which resets the failures) nor the window expiry can drop the reservations of checks still in flight.
    private readonly Dictionary<string, int> _inFlight = new();

    private sealed class FailedAttemptState
    {
        public int Count;
        public DateTimeOffset ExpiresAt;
    }

    private sealed class LoginAttempt : ILoginAttempt
    {
        private readonly LoginThrottle _owner;
        private readonly string _key;
        private int _done;

        public LoginAttempt(LoginThrottle owner, string key)
        {
            _owner = owner;
            _key = key;
        }

        private bool Finish() => Interlocked.Exchange(ref _done, 1) == 0;

        public void Succeeded()
        {
            if (!Finish()) return;
            lock (_owner._sync)
            {
                _owner.ReleaseLocked(_key);
                _owner._cache.Remove(_key);   // failures and window reset; other checks keep their reservations
            }
        }

        public void Failed()
        {
            if (!Finish()) return;
            lock (_owner._sync)
            {
                _owner.ReleaseLocked(_key);
                _owner.CountFailureLocked(_key, DateTimeOffset.UtcNow);
            }
        }

        public void Dispose()
        {
            if (!Finish()) return;
            lock (_owner._sync)
            {
                _owner.ReleaseLocked(_key);
            }
        }
    }

    public LoginThrottle(IMemoryCache cache, IConfiguration config)
    {
        _cache = cache;
        _maxFailedAttempts = Math.Max(1, config.GetValue<int?>("RateLimiting:LoginMaxFailedAttempts") ?? 5);
        var lockoutMinutes = Math.Max(1, config.GetValue<int?>("RateLimiting:LoginLockoutMinutes") ?? 15);
        _lockoutWindow = TimeSpan.FromMinutes(lockoutMinutes);
    }

    private static string KeyFor(string email) => $"login-fail:{email.Trim().ToLowerInvariant()}";

    private static long RetryAfter(FailedAttemptState state, DateTimeOffset now) =>
        Math.Max(1, (long)Math.Ceiling((state.ExpiresAt - now).TotalSeconds));

    // Live (unexpired) failure state of the account, or null. Caller holds _sync.
    private FailedAttemptState? LiveFailuresLocked(string key, DateTimeOffset now)
    {
        if (!_cache.TryGetValue(key, out FailedAttemptState? state) || state == null) return null;
        if (state.ExpiresAt > now) return state;
        _cache.Remove(key);
        return null;
    }

    // Counts one failure; the window starts at the first failure and is not extended by later ones. Caller holds _sync.
    private FailedAttemptState CountFailureLocked(string key, DateTimeOffset now)
    {
        var state = LiveFailuresLocked(key, now);
        if (state == null)
        {
            state = new FailedAttemptState { ExpiresAt = now.Add(_lockoutWindow) };
            _cache.Set(key, state, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = _lockoutWindow });
        }
        state.Count++;
        return state;
    }

    private int InFlightLocked(string key) => _inFlight.TryGetValue(key, out var n) ? n : 0;

    // Caller holds _sync.
    private void ReleaseLocked(string key)
    {
        var n = InFlightLocked(key) - 1;
        if (n > 0) _inFlight[key] = n;
        else _inFlight.Remove(key);
    }

    public ILoginAttempt? TryBeginAttempt(string email, out long retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        var key = KeyFor(email);
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var failures = LiveFailuresLocked(key, now);
            var inFlight = InFlightLocked(key);
            if ((failures?.Count ?? 0) + inFlight >= _maxFailedAttempts)
            {
                // Locked out: until the window ends. Full only because of running checks: they end within seconds.
                retryAfterSeconds = failures != null && failures.Count >= _maxFailedAttempts ? RetryAfter(failures, now) : 1;
                return null;
            }
            _inFlight[key] = inFlight + 1;
            return new LoginAttempt(this, key);
        }
    }

    public bool IsThrottled(string email, out long retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        var key = KeyFor(email);
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var state = LiveFailuresLocked(key, now);
            if (state == null || state.Count < _maxFailedAttempts) return false;
            retryAfterSeconds = RetryAfter(state, now);
            return true;
        }
    }

    public bool RecordFailure(string email, out long retryAfterSeconds)
    {
        var key = KeyFor(email);
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var state = CountFailureLocked(key, now);
            // Allow up to _maxFailedAttempts failed 401 responses; throttle subsequent attempts.
            if (state.Count > _maxFailedAttempts)
            {
                retryAfterSeconds = RetryAfter(state, now);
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
