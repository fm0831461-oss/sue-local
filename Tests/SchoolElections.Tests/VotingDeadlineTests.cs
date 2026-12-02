using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.DTOs;
using SchoolElections.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

[Collection("SueIntegration")]
public class VotingDeadlineTests
{
    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };
    private readonly TestWebAppFactory _factory;

    public VotingDeadlineTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    private static async Task MoveVotingDeadlineAsync(IServiceProvider services, DateTime deadline)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var phase = await db.Phases.SingleAsync(p => p.ClassId == 1 && p.CommitteeId == 101 && p.RoundNo == 1);
        phase.VotingDeadline = deadline;
        await db.SaveChangesAsync();
    }

    [TestDbFact]
    public async Task ClassSubmit_IsAcceptedWithinTheGracePeriod_AndRejectedAfterIt()
    {
        await _factory.ResetAndStartElectionAsync();
        // No PhaseTimerBackgroundService here, so only the submit rule itself can reject the late vote.
        await using var race = RaceTestFactory.Create(_factory);
        var tokens = new Dictionary<string, string>();

        var t1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "teacher.s1@sue-test.local", "TeacherTest!123");
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");
        var s1b2 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy2@sue-test.local", "StudentTest!123");

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        var ballot = await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var candId = ballot![0].Candidates[0].CandidateId;
        foreach (var c in new[] { s1b1, s1b2 })
            Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = candId })).StatusCode);

        var grace = race.Services.GetRequiredService<IConfiguration>().GetValue<int?>("TimerSettings:ClosingGraceSeconds") ?? 60;

        // Deadline passed 10 s ago, still inside the grace period: accepted.
        await MoveVotingDeadlineAsync(race.Services, DateTime.UtcNow.AddSeconds(-10));
        using var inGrace = await s1b1.PostAsync("/api/Voting/submit", null);
        Assert.Equal(HttpStatusCode.OK, inGrace.StatusCode);

        // Deadline + grace passed (the timer just hasn't closed the voting yet): rejected.
        await MoveVotingDeadlineAsync(race.Services, DateTime.UtcNow.AddSeconds(-(grace + 30)));
        using var late = await s1b2.PostAsync("/api/Voting/submit", null);
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Contains("voting time is over", await late.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        using var scope = race.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Votes.CountAsync(v => v.ClassId == 1));
    }
}
