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
    // state and lose counts. Every read-modify-write of the per-account state happens under this lock (login
    // failures are rare and the critical section is tiny, so one lock is enough).
    private readonly object _sync = new();

    private sealed class FailedAttemptState
    {
        public int Count;
        public int InFlight;
        public DateTimeOffset ExpiresAt;
    }

    private sealed class LoginAttempt : ILoginAttempt
    {
        private readonly LoginThrottle _owner;
        private readonly string _key;
        private readonly FailedAttemptState _reserved;
        private int _done;

        public LoginAttempt(LoginThrottle owner, string key, FailedAttemptState reserved)
        {
            _owner = owner;
            _key = key;
            _reserved = reserved;
        }

        private bool Finish() => Interlocked.Exchange(ref _done, 1) == 0;

        public void Succeeded()
        {
            if (!Finish()) return;
            lock (_owner._sync)
            {
                _reserved.InFlight--;
                _owner._cache.Remove(_key);
            }
        }

        public void Failed()
        {
            if (!Finish()) return;
            lock (_owner._sync)
            {
                _reserved.InFlight--;
                _owner.CountFailureLocked(_key, DateTimeOffset.UtcNow);
            }
        }

        public void Dispose()
        {
            if (!Finish()) return;
            lock (_owner._sync)
            {
                _reserved.InFlight--;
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

    // Live (unexpired) state of the account, or null. Caller holds _sync.
    private FailedAttemptState? LiveStateLocked(string key, DateTimeOffset now)
    {
        if (!_cache.TryGetValue(key, out FailedAttemptState? state) || state == null) return null;
        if (state.ExpiresAt > now) return state;
        _cache.Remove(key);
        return null;
    }

    // Counts one failure; the lockout window starts at the first counted failure. Caller holds _sync.
    private FailedAttemptState CountFailureLocked(string key, DateTimeOffset now)
    {
        var state = LiveStateLocked(key, now);
        if (state == null)
        {
            state = new FailedAttemptState();
            _cache.Set(key, state);
        }
        if (state.Count == 0)
        {
            state.ExpiresAt = now.Add(_lockoutWindow);
            _cache.Set(key, state, state.ExpiresAt);
        }
        state.Count++;
        return state;
    }

    public ILoginAttempt? TryBeginAttempt(string email, out long retryAfterSeconds)
    {
        retryAfterSeconds = 0;
        var key = KeyFor(email);
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var state = LiveStateLocked(key, now);
            if (state == null)
            {
                // Holds only in-flight attempts until the first failure starts the real window.
                state = new FailedAttemptState { ExpiresAt = now.Add(_lockoutWindow) };
                _cache.Set(key, state, state.ExpiresAt);
            }
            if (state.Count + state.InFlight >= _maxFailedAttempts)
            {
                retryAfterSeconds = RetryAfter(state, now);
                return null;
            }
            state.InFlight++;
            return new LoginAttempt(this, key, state);
        }
    }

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
