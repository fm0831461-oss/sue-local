using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using SchoolElections.Services;
using Xunit;

namespace SchoolElections.Tests;

// Pure unit tests (no database): the per-account login throttle must count every failure, even concurrent ones.
public class LoginThrottleTests
{
    private static LoginThrottle CreateThrottle(int maxFailedAttempts)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:LoginMaxFailedAttempts"] = maxFailedAttempts.ToString(),
                ["RateLimiting:LoginLockoutMinutes"] = "15"
            })
            .Build();
        return new LoginThrottle(new MemoryCache(new MemoryCacheOptions()), config);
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
