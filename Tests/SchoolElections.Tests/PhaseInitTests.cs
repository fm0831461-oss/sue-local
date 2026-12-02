using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.Models;
using System.Net;
using Xunit;

namespace SchoolElections.Tests;

[Collection("SueIntegration")]
public class PhaseInitTests
{
    private readonly TestWebAppFactory _factory;

    public PhaseInitTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task ConcurrentFirstReads_CreateEachMissingClassPhaseOnlyOnce()
    {
        await _factory.ResetAndStartElectionAsync();

        int committeeCount;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // A class whose phases do not exist yet (e.g. a class added after the election started).
            var phases = await db.Phases.Where(p => p.ClassId == 2).ToListAsync();
            committeeCount = phases.Select(p => p.CommitteeId).Distinct().Count();
            Assert.True(committeeCount > 0);
            db.Phases.RemoveRange(phases);
            await db.SaveChangesAsync();
        }

        var supTok = await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");
        var stuTok = await _factory.LoginTokenAsync("s2.boy1@sue-test.local", "StudentTest!123");

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, 12).Select(async i =>
        {
            using var c = TestWebAppFactory.CreateAuthedClient(_factory, i % 2 == 0 ? supTok : stuTok);
            await gate.Task;
            using var resp = await c.GetAsync(i % 2 == 0 ? "/api/Admin/classes" : "/api/Election/stage");
            return resp.StatusCode;
        }).ToList();
        gate.SetResult();
        var statuses = await Task.WhenAll(requests);
        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.OK, s));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var created = await db.Phases.AsNoTracking().Where(p => p.ClassId == 2).ToListAsync();
            var duplicates = created.GroupBy(p => (p.CommitteeId, p.RoundNo)).Where(g => g.Count() > 1).ToList();
            Assert.True(duplicates.Count == 0,
                $"Duplicate class phases: {string.Join(", ", duplicates.Select(g => $"committee {g.Key.CommitteeId} round {g.Key.RoundNo} x{g.Count()}"))}");
            Assert.Equal(committeeCount, created.Count);
        }
    }
}
