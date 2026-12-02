using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.DTOs;
using SchoolElections.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

// Races between a student submission that already passed its stage checks and an admin stage change.
// VoteInsertDelayInterceptor holds the vote INSERT open inside the submit transaction, then the admin acts.
[Collection("SueIntegration")]
public class StageLockRaceTests
{
    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };
    private readonly TestWebAppFactory _factory;

    public StageLockRaceTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task SchoolVote_InFlightWhileAdminClosesVoting_IsCountedInTheResult()
    {
        await _factory.ResetAndStartElectionAsync();
        var interceptor = new VoteInsertDelayInterceptor();
        await using var race = RaceTestFactory.Create(_factory, interceptor);
        var tokens = new Dictionary<string, string>();

        var t1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "teacher.s1@sue-test.local", "TeacherTest!123");
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");
        var s1g1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.girl1@sue-test.local", "StudentTest!123");
        var sup = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "superadmin@sue-test.local", "SuperTest!123");

        // S1 Secretary (boy1) and Assistant (girl1) win unopposed and form the school pool.
        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        await s1g1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 102 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/start-nomination?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1g1.PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-secretary-voting?minutes=30", null)).StatusCode);

        // 1-0 for boy1 ...
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PostAsJsonAsync("/api/SchoolElection/vote", new { candidateId = 10101 })).StatusCode);

        // ... girl1's vote for herself is in flight (checks passed, INSERT held) when the SuperAdmin closes voting.
        interceptor.Arm();
        var voteTask = s1g1.PostAsJsonAsync("/api/SchoolElection/vote", new { candidateId = 10106 });
        await interceptor.Reached.WaitAsync(TimeSpan.FromSeconds(10));
        var closeTask = sup.PostAsync("/api/SchoolElection/admin/close-voting", null);

        using var voteResp = await voteTask;
        using var closeResp = await closeTask;

        Assert.Equal(HttpStatusCode.OK, voteResp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, closeResp.StatusCode);

        // The accepted vote must be part of the result: 1-1 is a tie, not a 1-0 win for boy1.
        using var scope = race.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var election = await db.Elections.AsNoTracking().SingleAsync(e => e.IsActive == true);
        Assert.Equal("SecretaryTie", election.SchoolStage);
        Assert.Equal(2, await db.Votes.CountAsync(v => v.ClassId == null));
    }

    [TestDbFact]
    public async Task ClassVote_InFlightWhileAdminClosesVoting_CommitsBeforeTheCloseCompletes()
    {
        await _factory.ResetAndStartElectionAsync();
        var interceptor = new VoteInsertDelayInterceptor();
        await using var race = RaceTestFactory.Create(_factory, interceptor);
        var tokens = new Dictionary<string, string>();

        var t1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "teacher.s1@sue-test.local", "TeacherTest!123");
        var s1b1 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy1@sue-test.local", "StudentTest!123");
        var s1b2 = await RaceTestFactory.ClientAsAsync(race, _factory, tokens, "s1.boy2@sue-test.local", "StudentTest!123");

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        var ballot = await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var candId = ballot![0].Candidates[0].CandidateId;
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = candId })).StatusCode);

        var order = 0;
        int voteDone = 0, closeDone = 0;

        interceptor.Arm();
        var voteTask = Task.Run(async () =>
        {
            var resp = await s1b1.PostAsync("/api/Voting/submit", null);
            voteDone = Interlocked.Increment(ref order);
            return resp;
        });
        await interceptor.Reached.WaitAsync(TimeSpan.FromSeconds(10));
        var closeTask = Task.Run(async () =>
        {
            var resp = await t1.PostAsync("/api/Admin/classes/1/close-voting", null);
            closeDone = Interlocked.Increment(ref order);
            return resp;
        });

        using var voteResp = await voteTask;
        using var closeResp = await closeTask;

        Assert.Equal(HttpStatusCode.OK, voteResp.StatusCode);
        Assert.Equal(HttpStatusCode.OK, closeResp.StatusCode);
        // The close has to wait for the in-flight vote: a vote must never be accepted after voting was closed.
        Assert.True(voteDone < closeDone, $"vote finished #{voteDone}, close finished #{closeDone}");

        using var scope = race.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var vote = await db.Votes.AsNoTracking().SingleAsync(v => v.ClassId == 1);
        var phase = await db.Phases.AsNoTracking().SingleAsync(p => p.Id == vote.PhaseId);
        Assert.NotNull(phase.VotingEndedAt);
    }
    [TestDbFact]
    public async Task AssignRemaining_WhileStudentNominatesForACommittee_NeverNominatesTheSameStudentTwice()
    {
        await _factory.ResetAndStartElectionAsync();
        var interceptor = new CandidateInsertDelayInterceptor();
        await using var race = RaceTestFactory.Create(_factory, interceptor);
        var tokens = new Dictionary<string, string>();

        async Task<HttpClient> As(string user, string password = "StudentTest!123") =>
            await RaceTestFactory.ClientAsAsync(race, _factory, tokens, $"{user}@sue-test.local", password);

        var sup = await As("superadmin", "SuperTest!123");

        // Every class gets an unopposed boy Secretary and girl Assistant: a school pool of 4 boys and 4 girls.
        foreach (var c in new[] { 1, 2, 3, 4 })
        {
            var teacher = await As($"teacher.s{c}", "TeacherTest!123");
            Assert.Equal(HttpStatusCode.OK, (await (await As($"s{c}.boy1")).PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await teacher.PostAsync($"/api/Admin/classes/{c}/advance-to-voting?minutes=30", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await (await As($"s{c}.girl1")).PostAsJsonAsync("/api/Election/nominate", new { committeeId = 102 })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await teacher.PostAsync($"/api/Admin/classes/{c}/advance-to-voting?minutes=30", null)).StatusCode);
        }

        // School Secretary and Assistant are decided unopposed (s1.boy1, s1.girl1): 6 losers for 5 committees.
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/start-nomination?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await As("s1.boy1")).PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-secretary-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-assistant-nomination?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await As("s1.girl1")).PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-assistant-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-committees-nomination?minutes=30", null)).StatusCode);

        // Five losers pick 103..106; only s4.girl1 is left and only committee 107 is empty.
        var picks = new (string user, int committee)[] { ("s2.boy1", 103), ("s3.boy1", 104), ("s4.boy1", 105), ("s2.girl1", 106), ("s3.girl1", 103) };
        foreach (var (user, committee) in picks)
            Assert.Equal(HttpStatusCode.OK, (await (await As(user)).PostAsJsonAsync("/api/SchoolElection/nominate-committee", new { committeeId = committee })).StatusCode);

        // s4.girl1 nominates for 104 (held in flight) while the SuperAdmin fills the empty committees.
        var lastStudent = await As("s4.girl1");
        interceptor.Arm();
        var nominateTask = lastStudent.PostAsJsonAsync("/api/SchoolElection/nominate-committee", new { committeeId = 104 });
        await interceptor.Reached.WaitAsync(TimeSpan.FromSeconds(10));
        var assignTask = sup.PostAsync("/api/SchoolElection/admin/assign-remaining", null);

        using var nominateResp = await nominateTask;
        using var assignResp = await assignTask;
        Assert.Equal(HttpStatusCode.OK, nominateResp.StatusCode);

        using var scope = race.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var schoolCommitteeCandidacies = await (
            from cand in db.Candidates.AsNoTracking()
            join p in db.Phases.AsNoTracking() on cand.PhaseId equals p.Id
            where p.ClassId == null && p.CommitteeId >= 103 && cand.Status == "Active"
            select cand.AccountId).ToListAsync();
        var duplicates = schoolCommitteeCandidacies.GroupBy(a => a).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(duplicates.Count == 0, $"Nominated for more than one school committee: {string.Join(", ", duplicates)}");
        Assert.Equal(HttpStatusCode.BadRequest, assignResp.StatusCode);   // nobody is left for committee 107
    }
}
