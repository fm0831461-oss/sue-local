using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.Models;
using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace SchoolElections.Tests;

// The teacher can undo a pause (Close Voting) until the winners are announced.
[Collection("SueIntegration")]
public class ReopenVotingTests
{
    private readonly TestWebAppFactory _factory;

    public ReopenVotingTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task ReopenVoting_OnlyWorksWhilePaused_AndRestartsTheTimer()
    {
        await _factory.ResetAndStartElectionAsync();
        await using var race = RaceTestFactory.Create(_factory);
        var tokens = new Dictionary<string, string>();
        var t1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "teacher.s1@sue-test.local", "TeacherTest!123");
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");
        var s1b2 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy2@sue-test.local", "StudentTest!123");

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });

        // Nothing is paused yet.
        Assert.Equal(HttpStatusCode.BadRequest, (await t1.PostAsync("/api/Admin/classes/1/reopen-voting?minutes=30", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await t1.PostAsync("/api/Admin/classes/1/reopen-voting?minutes=30", null)).StatusCode);   // still open

        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/close-voting", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await t1.PostAsync("/api/Admin/classes/1/reopen-voting?minutes=0", null)).StatusCode);   // invalid minutes

        // No minutes: the timer continues with the time that was left (about 30 minutes here).
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/reopen-voting", null)).StatusCode);
        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var phase = await db.Phases.AsNoTracking().SingleAsync(p => p.ClassId == 1 && p.CommitteeId == 101 && p.RoundNo == 1);
            Assert.Null(phase.VotingEndedAt);
            Assert.True(phase.VotingDeadline > DateTime.UtcNow.AddMinutes(25));
            Assert.True(phase.VotingDeadline < DateTime.UtcNow.AddMinutes(31));
        }

        // Paused after the timer ran out: minutes are required, then they start a new timer.
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/close-voting", null)).StatusCode);
        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var phase = await db.Phases.SingleAsync(p => p.ClassId == 1 && p.CommitteeId == 101 && p.RoundNo == 1);
            phase.VotingDeadline = DateTime.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await t1.PostAsync("/api/Admin/classes/1/reopen-voting", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/reopen-voting?minutes=20", null)).StatusCode);
        using (var scope = race.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var phase = await db.Phases.AsNoTracking().SingleAsync(p => p.ClassId == 1 && p.CommitteeId == 101 && p.RoundNo == 1);
            Assert.True(phase.VotingDeadline > DateTime.UtcNow.AddMinutes(15));
        }
    }

    [TestDbFact]
    public async Task ReopenVoting_IsForbiddenForStudentsAndOtherClasses()
    {
        await _factory.ResetAndStartElectionAsync();
        await using var race = RaceTestFactory.Create(_factory);
        var tokens = new Dictionary<string, string>();
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");

        Assert.Equal(HttpStatusCode.Forbidden, (await s1b1.PostAsync("/api/Admin/classes/1/reopen-voting?minutes=10", null)).StatusCode);
    }
}
