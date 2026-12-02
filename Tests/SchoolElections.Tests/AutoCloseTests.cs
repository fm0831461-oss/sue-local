using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.Models;
using SchoolElections.Services;
using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace SchoolElections.Tests;

// The timer worker sees an expired deadline, then (while it waits for the stage lock) an admin extends the timer.
// When the worker finally gets the lock it must not close the voting.
[Collection("SueIntegration")]
public class AutoCloseTests
{
    private readonly TestWebAppFactory _factory;

    public AutoCloseTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    private static async Task<long> ActiveElectionIdAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Elections.AsNoTracking().SingleAsync(e => e.IsActive == true)).Id;
    }

    private static async Task ExtendInsideLockAsync(ExternalAppLock held, string sql, long id)
    {
        await using var cmd = held.Connection.CreateCommand();
        cmd.Transaction = held.Transaction;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@id", id);
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
    }

    [TestDbFact]
    public async Task SchoolAutoClose_DoesNotCloseVotingExtendedWhileItWaitedForTheLock()
    {
        await _factory.ResetAndStartElectionAsync();
        await using var race = RaceTestFactory.Create(_factory);   // no timer service of its own
        var tokens = new Dictionary<string, string>();
        var t1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "teacher.s1@sue-test.local", "TeacherTest!123");
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");
        var s1g1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.girl1@sue-test.local", "StudentTest!123");
        var sup = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "superadmin@sue-test.local", "SuperTest!123");

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        await s1g1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 102 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/start-nomination?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1g1.PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-secretary-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PostAsJsonAsync("/api/SchoolElection/vote", new { candidateId = 10101 })).StatusCode);

        var electionId = await ActiveElectionIdAsync(race.Services);
        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var e = await db.Elections.SingleAsync(x => x.Id == electionId);
            e.SchoolDeadline = DateTime.UtcNow.AddSeconds(-120);   // expired, grace included
            await db.SaveChangesAsync();
        }

        Task autoClose;
        await using (var held = await ExternalAppLock.AcquireAsync(_factory.ConnectionString, $"sue:stage:school:{electionId}"))
        {
            var scope = race.Services.CreateScope();
            autoClose = Task.Run(async () =>
            {
                using (scope) await scope.ServiceProvider.GetRequiredService<ISchoolElectionService>().AutoCloseExpiredAsync(electionId);
            });
            await Task.Delay(1000);   // the worker has seen the expired deadline and waits for the lock

            // The admin's "+10 min" commits while holding the stage lock.
            await ExtendInsideLockAsync(held,
                "UPDATE SUE.Election SET SchoolDeadline = DATEADD(minute, 10, SYSUTCDATETIME()) WHERE Id = @id", electionId);
            await held.CommitAsync();
        }
        await autoClose;

        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var e = await db.Elections.AsNoTracking().SingleAsync(x => x.Id == electionId);
            Assert.Equal("SecretaryVoting", e.SchoolStage);
        }
    }

    [TestDbFact]
    public async Task ClassAutoClose_DoesNotCloseVotingExtendedWhileItWaitedForTheLock()
    {
        await _factory.ResetAndStartElectionAsync();
        await using var race = RaceTestFactory.Create(_factory);
        var tokens = new Dictionary<string, string>();
        var t1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "teacher.s1@sue-test.local", "TeacherTest!123");
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");
        var s1b2 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy2@sue-test.local", "StudentTest!123");

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        var electionId = await ActiveElectionIdAsync(race.Services);
        long phaseId;
        DateTime seenDeadline;
        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var phase = await db.Phases.SingleAsync(p => p.ClassId == 1 && p.CommitteeId == 101 && p.RoundNo == 1);
            phase.VotingDeadline = DateTime.UtcNow.AddSeconds(-120);
            await db.SaveChangesAsync();
            phaseId = phase.Id;
            seenDeadline = (await db.Phases.AsNoTracking().SingleAsync(p => p.Id == phaseId)).VotingDeadline!.Value;
        }

        Task autoClose;
        await using (var held = await ExternalAppLock.AcquireAsync(_factory.ConnectionString, $"sue:stage:class:{electionId}:1"))
        {
            var scope = race.Services.CreateScope();
            autoClose = Task.Run(async () =>
            {
                using (scope) await scope.ServiceProvider.GetRequiredService<IClassElectionService>()
                    .CloseVotingIfStillOpenAsync(1, electionId, seenDeadline);
            });
            await Task.Delay(1000);
            await ExtendInsideLockAsync(held,
                "UPDATE SUE.Phase SET VotingDeadline = DATEADD(minute, 10, SYSUTCDATETIME()) WHERE Id = @id", phaseId);
            await held.CommitAsync();
        }
        await autoClose;

        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var phase = await db.Phases.AsNoTracking().SingleAsync(p => p.Id == phaseId);
            var lk = await scope.ServiceProvider.GetRequiredService<ILookupService>().GetAsync();
            Assert.Equal(lk.VotingId, phase.StatusId);
        }
    }
}
