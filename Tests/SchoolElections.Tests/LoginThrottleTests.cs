using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using SchoolElections.Services;
using Xunit;

namespace SchoolElections.Tests;

// Pure unit tests (no database): the per-account login throttle must count every failure, even concurrent ones.
public class LoginThrottleTests
{
    // Lets a test move the cache's clock (entry expiry) forward.
    private sealed class ManualClock : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    private static LoginThrottle CreateThrottle(int maxFailedAttempts, ManualClock? clock = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:LoginMaxFailedAttempts"] = maxFailedAttempts.ToString(),
                ["RateLimiting:LoginLockoutMinutes"] = "15"
            })
            .Build();
        var options = new MemoryCacheOptions();
        if (clock != null) options.Clock = clock;
        return new LoginThrottle(new MemoryCache(options), config);
    }

    [Fact]
    public void RecordFailure_ParallelFirstFailures_AreAllCounted()
    {
        const int maxFailedAttempts = 20;
        const int parallel = maxFailedAttempts + 1;   // exactly one attempt must end up throttled
        var throttle = CreateThrottle(maxFailedAttempts);

        for (var trial = 0; trial < 200; trial++)
        {
            var email = $"parallel{trial}@sue-test.local";
            using var barrier = new Barrier(parallel);
            var throttled = new bool[parallel];

            var threads = Enumerable.Range(0, parallel).Select(i => new Thread(() =>
            {
                barrier.SignalAndWait();
                throttled[i] = throttle.RecordFailure(email, out _);
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());

            Assert.True(throttled.Count(t => t) == 1,
                $"trial {trial}: {throttled.Count(t => t)} of {parallel} concurrent failures were throttled (expected exactly 1; lost counts)");
            Assert.True(throttle.IsThrottled(email, out var retryAfter));
            Assert.True(retryAfter > 0);
        }
    }

    [Fact]
    public void TryBeginAttempt_ParallelAttempts_AdmitExactlyTheLimit()
    {
        const int maxFailedAttempts = 5;
        const int parallel = 40;
        var throttle = CreateThrottle(maxFailedAttempts);

        for (var trial = 0; trial < 100; trial++)
        {
            var email = $"admit{trial}@sue-test.local";
            using var barrier = new Barrier(parallel);
            var slots = new ILoginAttempt?[parallel];

            var threads = Enumerable.Range(0, parallel).Select(i => new Thread(() =>
            {
                barrier.SignalAndWait();
                slots[i] = throttle.TryBeginAttempt(email, out _);   // all still in flight: none has an outcome yet
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());

            var admitted = slots.Where(a => a != null).ToList();
            Assert.True(admitted.Count == maxFailedAttempts,
                $"trial {trial}: {admitted.Count} of {parallel} parallel attempts were admitted (expected {maxFailedAttempts})");
            Assert.Null(throttle.TryBeginAttempt(email, out var retryAfter));
            Assert.True(retryAfter > 0);

            // Every admitted attempt fails: the account is locked out.
            admitted.ForEach(a => { a!.Failed(); a.Dispose(); });
            Assert.True(throttle.IsThrottled(email, out _));
            Assert.Null(throttle.TryBeginAttempt(email, out _));
        }
    }

    [Fact]
    public void TryBeginAttempt_OutcomesReleaseOrKeepTheSlot()
    {
        var throttle = CreateThrottle(2);
        const string email = "slot@sue-test.local";

        // No outcome (the check threw): the slot is freed and nothing is counted.
        using (throttle.TryBeginAttempt(email, out _)) { }
        using (throttle.TryBeginAttempt(email, out _)) { }
        Assert.False(throttle.IsThrottled(email, out _));

        // A failure keeps its slot as a counted failure.
        using (var a = throttle.TryBeginAttempt(email, out _)) a!.Failed();
        var inFlight = throttle.TryBeginAttempt(email, out _);
        Assert.NotNull(inFlight);
        Assert.Null(throttle.TryBeginAttempt(email, out _));   // 1 failure + 1 in flight = limit

        // Success clears the account.
        inFlight!.Succeeded();
        inFlight.Dispose();
        Assert.False(throttle.IsThrottled(email, out _));
        using var b = throttle.TryBeginAttempt(email, out _);
        using var c = throttle.TryBeginAttempt(email, out _);
        Assert.NotNull(b);
        Assert.NotNull(c);
    }

    private static int OpenSlots(LoginThrottle throttle, string email, List<ILoginAttempt> into)
    {
        var opened = 0;
        for (var i = 0; i < 20; i++)
        {
            var a = throttle.TryBeginAttempt(email, out _);
            if (a == null) break;
            into.Add(a);
            opened++;
        }
        return opened;
    }

    [Fact]
    public void Succeeded_KeepsTheOtherInFlightReservations()
    {
        var throttle = CreateThrottle(5);
        const string email = "pending@sue-test.local";
        var slots = new List<ILoginAttempt>();
        Assert.Equal(5, OpenSlots(throttle, email, slots));

        // 1 check succeeds while 4 are still running: only 1 new slot may open, not 5.
        slots[0].Succeeded();
        slots[0].Dispose();
        var more = new List<ILoginAttempt>();
        Assert.Equal(1, OpenSlots(throttle, email, more));

        // The 4 older checks finish without an outcome: their slots free up again.
        foreach (var a in slots.Skip(1)) a.Dispose();
        Assert.Equal(4, OpenSlots(throttle, email, more));
    }

    [Fact]
    public void Succeeded_ResetsTheFailuresButNotTheInFlightCount()
    {
        var throttle = CreateThrottle(5);
        const string email = "reset@sue-test.local";
        var slots = new List<ILoginAttempt>();
        Assert.Equal(5, OpenSlots(throttle, email, slots));
        slots[0].Failed();
        slots[1].Failed();                    // 2 failures + 3 in flight

        slots[2].Succeeded();                 // failures reset; 2 still in flight
        var more = new List<ILoginAttempt>();
        Assert.Equal(3, OpenSlots(throttle, email, more));
        Assert.False(throttle.IsThrottled(email, out _));
    }

    [Fact]
    public void InFlightReservations_SurviveTheFailureWindowExpiry()
    {
        var clock = new ManualClock();
        var throttle = CreateThrottle(5, clock);
        const string email = "expiry@sue-test.local";
        var slots = new List<ILoginAttempt>();
        Assert.Equal(5, OpenSlots(throttle, email, slots));
        slots[0].Failed();                    // 1 failure + 4 in flight

        clock.UtcNow = clock.UtcNow.AddMinutes(16);   // the 15 min failure window has expired in the cache
        var more = new List<ILoginAttempt>();
        Assert.Equal(1, OpenSlots(throttle, email, more));   // the failure is gone, the 4 running checks are not

        // Failures still expire as before.
        foreach (var a in slots.Skip(1).Concat(more)) { a.Failed(); a.Dispose(); }
        Assert.Null(throttle.TryBeginAttempt(email, out _));
        clock.UtcNow = clock.UtcNow.AddMinutes(16);
        Assert.Equal(5, OpenSlots(throttle, email, new List<ILoginAttempt>()));
    }

    [Fact]
    public void Clear_ResetsTheAccount()
    {
        var throttle = CreateThrottle(2);
        throttle.RecordFailure("x@sue-test.local", out _);
        throttle.RecordFailure("X@sue-test.local ", out _);
        Assert.True(throttle.IsThrottled("x@sue-test.local", out _));

        throttle.Clear("x@sue-test.local");
        Assert.False(throttle.IsThrottled("x@sue-test.local", out _));
        Assert.False(throttle.RecordFailure("x@sue-test.local", out _));
    }
}
