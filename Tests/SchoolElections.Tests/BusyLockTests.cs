using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

// When a DbLockService lock can't be taken in time the API answers a safe, retryable 503 with a { message },
// never a generic 500.
[Collection("SueIntegration")]
public class BusyLockTests
{
    private const string BusyMessage = "The election is busy right now. Please try again in a moment.";
    private readonly TestWebAppFactory _factory;

    public BusyLockTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    private static async Task AssertBusyAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        Assert.True(resp.Headers.RetryAfter != null, "Retry-After header missing");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(BusyMessage, doc.RootElement.GetProperty("message").GetString());
    }

    [TestDbFact]
    public async Task PhaseInitLockTimeout_Returns503WithRetryableMessage()
    {
        await _factory.ResetAndStartElectionAsync();
        long electionId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            electionId = (await db.Elections.AsNoTracking().SingleAsync(e => e.IsActive == true)).Id;
            db.Phases.RemoveRange(await db.Phases.Where(p => p.ClassId == 2).ToListAsync());
            await db.SaveChangesAsync();
        }

        var student = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s2.boy1@sue-test.local", "StudentTest!123"));

        // Another request is initializing class 2 and holds its init lock longer than the 5 s lock timeout.
        await using (await ExternalAppLock.AcquireAsync(_factory.ConnectionString, $"sue:phase-init:{electionId}:2"))
        {
            using var resp = await student.GetAsync("/api/Election/stage");
            await AssertBusyAsync(resp);
        }

        // Once the lock is free the same request works.
        using var ok = await student.GetAsync("/api/Election/stage");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [TestDbFact]
    public async Task VoteLockTimeout_Returns503WithRetryableMessage()
    {
        await _factory.ResetAndStartElectionAsync();
        long electionId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            electionId = (await db.Elections.AsNoTracking().SingleAsync(e => e.IsActive == true)).Id;
        }

        var student = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));

        // An admin stage change of class 1 is running (exclusive stage lock) for longer than the lock timeout.
        await using (await ExternalAppLock.AcquireAsync(_factory.ConnectionString, $"sue:stage:class:{electionId}:1"))
        {
            using var resp = await student.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
            await AssertBusyAsync(resp);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.Candidates.CountAsync());
        }
    }
}
