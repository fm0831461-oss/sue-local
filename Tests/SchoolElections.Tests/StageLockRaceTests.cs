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

        var t1 = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1g1 = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("s1.girl1@sue-test.local", "StudentTest!123"));
        var sup = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123"));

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

        var t1 = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1b2 = TestWebAppFactory.CreateAuthedClient(race, await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123"));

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
}
