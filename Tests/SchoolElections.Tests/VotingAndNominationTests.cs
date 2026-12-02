using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.DTOs;
using SchoolElections.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

[Collection("SueIntegration")]
public class VotingAndNominationTests
{
    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };
    private readonly TestWebAppFactory _factory;

    public VotingAndNominationTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task Voting_OutsideVotingPhase_Returns400()
    {
        await _factory.ResetAndStartElectionAsync();

        var stuTok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        using var stu = TestWebAppFactory.CreateAuthedClient(_factory, stuTok);

        using var draftResp = await stu.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = 1 });
        using var submitResp = await stu.PostAsync("/api/Voting/submit", null);

        Assert.Equal(HttpStatusCode.BadRequest, draftResp.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, submitResp.StatusCode);
    }

    [TestDbFact]
    public async Task Voting_CandidateFromAnotherClassOrWrongCommittee_Returns400()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var t2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s2@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123"));
        var s2b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s2.boy1@sue-test.local", "StudentTest!123"));
        var s2b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s2.boy2@sue-test.local", "StudentTest!123"));

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s2b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s2b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });

        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await t2.PostAsync("/api/Admin/classes/2/advance-to-voting?minutes=30", null)).StatusCode);

        var s1Ballot = await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var s2Ballot = await s2b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var s1CandId = s1Ballot![0].Candidates[0].CandidateId;
        var s2CandId = s2Ballot![0].Candidates[0].CandidateId;

        using var otherClassResp = await s1b1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = s2CandId });
        using var wrongCommitteeResp = await s1b1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 103, candidateId = s1CandId });

        Assert.Equal(HttpStatusCode.BadRequest, otherClassResp.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongCommitteeResp.StatusCode);
    }

    [TestDbFact]
    public async Task Voting_SequentialAndParallelDoubleVote_RecordsExactlyOneVote()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1Tok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        var s1b2Tok = await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123");
        var s1g1Tok = await _factory.LoginTokenAsync("s1.girl1@sue-test.local", "StudentTest!123");

        using var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, s1b1Tok);
        using var s1b2 = TestWebAppFactory.CreateAuthedClient(_factory, s1b2Tok);
        using var s1g1 = TestWebAppFactory.CreateAuthedClient(_factory, s1g1Tok);

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        var ballot = await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var candId = ballot![0].Candidates[0].CandidateId;

        // Sequential duplicate vote
        await s1b1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = candId });
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PostAsync("/api/Voting/submit", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s1b1.PostAsync("/api/Voting/submit", null)).StatusCode);

        // Parallel duplicate vote (10 concurrent submits for s1.girl1)
        await s1g1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = candId });
        const int parallelCount = 10;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, parallelCount).Select(async _ =>
        {
            using var c = TestWebAppFactory.CreateAuthedClient(_factory, s1g1Tok);
            await gate.Task;
            using var resp = await c.PostAsync("/api/Voting/submit", null);
            return resp.StatusCode;
        }).ToList();

        gate.SetResult();
        var statuses = await Task.WhenAll(tasks);

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(parallelCount - 1, statuses.Count(s => s == HttpStatusCode.BadRequest));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var totalVotes = await db.Votes.CountAsync();
        Assert.Equal(2, totalVotes);
    }

    [TestDbFact]
    public async Task SchoolVoting_ParallelDoubleVote_RecordsExactlyOneVote()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1Tok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        var s1g1Tok = await _factory.LoginTokenAsync("s1.girl1@sue-test.local", "StudentTest!123");
        var supTok = await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");

        using var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, s1b1Tok);
        using var s1g1 = TestWebAppFactory.CreateAuthedClient(_factory, s1g1Tok);
        using var sup = TestWebAppFactory.CreateAuthedClient(_factory, supTok);

        // Unopposed S1 Secretary & Assistant populate the school pool
        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        await s1g1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 102 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/start-nomination?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s1g1.PostAsync("/api/SchoolElection/nominate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sup.PostAsync("/api/SchoolElection/admin/open-secretary-voting?minutes=30", null)).StatusCode);

        const int parallelCount = 8;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, parallelCount).Select(async _ =>
        {
            using var c = TestWebAppFactory.CreateAuthedClient(_factory, s1b1Tok);
            await gate.Task;
            using var resp = await c.PostAsJsonAsync("/api/SchoolElection/vote", new { candidateId = 10101 });
            return resp.StatusCode;
        }).ToList();

        gate.SetResult();
        var statuses = await Task.WhenAll(tasks);

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.OK));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var schoolVotes = await db.Votes.CountAsync(v => v.ClassId == null);
        Assert.Equal(1, schoolVotes);
    }

    [TestDbFact]
    public async Task MyCompetitors_HidesCountsAndWinnerUntilAnnounced()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123"));

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null);

        var ballot = await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var c1 = ballot![0].Candidates.First(c => c.StudentName == "S1 Boy 1").CandidateId;
        var c2 = ballot[0].Candidates.First(c => c.StudentName == "S1 Boy 2").CandidateId;

        var emails = new[]
        {
            "s1.boy1", "s1.boy2", "s1.boy3", "s1.boy4", "s1.boy5",
            "s1.girl1", "s1.girl2", "s1.girl3", "s1.girl4", "s1.girl5"
        };
        for (int i = 0; i < emails.Length; i++)
        {
            using var voter = TestWebAppFactory.CreateAuthedClient(_factory,
                await _factory.LoginTokenAsync($"{emails[i]}@sue-test.local", "StudentTest!123"));
            await voter.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = i < 7 ? c1 : c2 });
            Assert.Equal(HttpStatusCode.OK, (await voter.PostAsync("/api/Voting/submit", null)).StatusCode);
        }

        // During Voting: counts and winners hidden
        var duringVoting = await s1b1.GetFromJsonAsync<MyCompetitorsResponseDto>("/api/Election/my-competitors", JsonOpt);
        Assert.False(duringVoting!.IsDecided);
        Assert.All(duringVoting.Competitors, c => { Assert.Null(c.VoteCount); Assert.False(c.IsWinner); });

        // During Closed (before Announce): still hidden
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/close-voting", null)).StatusCode);
        var duringClosed = await s1b1.GetFromJsonAsync<MyCompetitorsResponseDto>("/api/Election/my-competitors", JsonOpt);
        Assert.False(duringClosed!.IsDecided);
        Assert.All(duringClosed.Competitors, c => { Assert.Null(c.VoteCount); Assert.False(c.IsWinner); });

        // After Announce: final counts and winner revealed
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/announce", null)).StatusCode);
        var afterAnnounce = await s1b1.GetFromJsonAsync<MyCompetitorsResponseDto>("/api/Election/my-competitors", JsonOpt);
        Assert.True(afterAnnounce!.IsDecided);
        var winner = afterAnnounce.Competitors.Single(c => c.StudentName == "S1 Boy 1");
        var runnerUp = afterAnnounce.Competitors.Single(c => c.StudentName == "S1 Boy 2");
        Assert.Equal(7, winner.VoteCount);
        Assert.True(winner.IsWinner);
        Assert.Equal(3, runnerUp.VoteCount);
        Assert.False(runnerUp.IsWinner);
    }

    [TestDbFact]
    public async Task Nomination_ParallelDuplicatesAndCapacityLimit_EnforcedAtomically()
    {
        await _factory.ResetAndStartElectionAsync();

        var s1b1Tok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");

        // 1. Same student racing 8 parallel nominations
        var gate1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sameTasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            using var c = TestWebAppFactory.CreateAuthedClient(_factory, s1b1Tok);
            await gate1.Task;
            using var resp = await c.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
            return resp.StatusCode;
        }).ToList();
        gate1.SetResult();
        var sameStatuses = await Task.WhenAll(sameTasks);
        Assert.Equal(1, sameStatuses.Count(s => s == HttpStatusCode.OK));

        // 2. 8 distinct students racing for remaining 4 slots (MaxCandidatesPerCommittee = 5)
        var otherEmails = new[] { "boy2", "boy3", "boy4", "boy5", "girl1", "girl2", "girl3", "girl4" };
        var otherToks = new List<string>();
        foreach (var u in otherEmails)
            otherToks.Add(await _factory.LoginTokenAsync($"s1.{u}@sue-test.local", "StudentTest!123"));

        var gate2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capTasks = otherToks.Select(async tok =>
        {
            using var c = TestWebAppFactory.CreateAuthedClient(_factory, tok);
            await gate2.Task;
            using var resp = await c.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
            return resp.StatusCode;
        }).ToList();
        gate2.SetResult();
        var capStatuses = await Task.WhenAll(capTasks);
        Assert.Equal(4, capStatuses.Count(s => s == HttpStatusCode.OK));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(5, await db.Candidates.CountAsync());
    }

    [TestDbFact]
    public async Task Analytics_TiedCommittees_CountsOnlyRealVoteTies()
    {
        await _factory.ResetAndStartElectionAsync();

        var sup = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123"));
        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var t2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s2@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123"));
        var s2b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s2.boy1@sue-test.local", "StudentTest!123"));
        var s2b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s2.boy2@sue-test.local", "StudentTest!123"));

        // S1: 2-0 lead then pause -> NOT a tie
        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null);
        var s1c1 = (await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt))![0].Candidates[0].CandidateId;
        foreach (var v in new[] { s1b1, s1b2 })
        {
            await v.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = s1c1 });
            await v.PostAsync("/api/Voting/submit", null);
        }
        await t1.PostAsync("/api/Admin/classes/1/close-voting", null);

        // S2: 1-1 tie then pause -> IS a tie
        await s2b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s2b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await t2.PostAsync("/api/Admin/classes/2/advance-to-voting?minutes=30", null);
        var s2Cands = (await s2b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt))![0].Candidates;
        await s2b1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = s2Cands[0].CandidateId });
        await s2b1.PostAsync("/api/Voting/submit", null);
        await s2b2.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = s2Cands[1].CandidateId });
        await s2b2.PostAsync("/api/Voting/submit", null);
        await t2.PostAsync("/api/Admin/classes/2/close-voting", null);

        var analytics = await sup.GetFromJsonAsync<AdminAnalyticsDto>("/api/Admin/analytics", JsonOpt);
        var s1Stats = analytics!.Classes.Single(c => c.ClassName == "S1");
        var s2Stats = analytics.Classes.Single(c => c.ClassName == "S2");
        Assert.Equal(0, s1Stats.TiedCommittees);
        Assert.Equal(1, s2Stats.TiedCommittees);
    }
}
