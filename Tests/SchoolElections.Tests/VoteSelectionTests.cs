using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.DTOs;
using SchoolElections.Models;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

// POST /Voting/submit may carry the picks the student confirmed; the server must only record them if its saved
// drafts are exactly those picks.
[Collection("SueIntegration")]
public class VoteSelectionTests
{
    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };
    private readonly TestWebAppFactory _factory;

    public VoteSelectionTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task Submit_WithConfirmedPicksDifferentFromSavedDraft_Returns409AndRecordsNothing()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123"));

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        var ballot = await s1b1.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var a = ballot![0].Candidates[0].CandidateId;
        var b = ballot[0].Candidates[1].CandidateId;

        // The server holds B (e.g. a late save from another tab), the student confirmed A.
        Assert.Equal(HttpStatusCode.OK, (await s1b1.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = b })).StatusCode);
        using var mismatch = await s1b1.PostAsJsonAsync("/api/Voting/submit", new { picks = new[] { new { committeeId = 101, candidateId = a } } });
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Contains("Your selection changed, please review and confirm again.", await mismatch.Content.ReadAsStringAsync());

        // Missing committees in the confirmed picks are a mismatch too.
        using var incomplete = await s1b1.PostAsJsonAsync("/api/Voting/submit", new { picks = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Conflict, incomplete.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.Votes.CountAsync());
        }

        // Matching picks are recorded.
        using var match = await s1b1.PostAsJsonAsync("/api/Voting/submit", new { picks = new[] { new { committeeId = 101, candidateId = b } } });
        Assert.Equal(HttpStatusCode.OK, match.StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var vote = await db.Votes.AsNoTracking().SingleAsync();
            Assert.Equal(b, vote.CandidateId);
        }

        // Old clients (no body) keep the previous behavior.
        Assert.Equal(HttpStatusCode.OK, (await s1b2.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = a })).StatusCode);
        using var legacy = await s1b2.PostAsync("/api/Voting/submit", null);
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
    }

    [TestDbFact]
    public async Task Submit_WithMalformedPicks_Returns400WithMessageAndRecordsNothing()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123"));
        var s1b1 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123"));
        var s1b2 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy2@sue-test.local", "StudentTest!123"));
        var s1b3 = TestWebAppFactory.CreateAuthedClient(_factory, await _factory.LoginTokenAsync("s1.boy3@sue-test.local", "StudentTest!123"));

        await s1b1.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        await s1b2.PostAsJsonAsync("/api/Election/nominate", new { committeeId = 101 });
        Assert.Equal(HttpStatusCode.OK, (await t1.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);

        var ballot = await s1b3.GetFromJsonAsync<List<BallotCommitteeDto>>("/api/Voting/ballot", JsonOpt);
        var a = ballot![0].Candidates[0].CandidateId;
        Assert.Equal(HttpStatusCode.OK, (await s1b3.PutAsJsonAsync("/api/Voting/draft", new { committeeId = 101, candidateId = a })).StatusCode);

        var malformed = new Dictionary<string, string>
        {
            ["null pick"] = "{\"picks\":[null]}",
            ["null among valid picks"] = $"{{\"picks\":[{{\"committeeId\":101,\"candidateId\":{a}}},null]}}",
            ["zero committee id"] = $"{{\"picks\":[{{\"committeeId\":0,\"candidateId\":{a}}}]}}",
            ["negative candidate id"] = "{\"picks\":[{\"committeeId\":101,\"candidateId\":-1}]}",
            ["missing candidate id"] = "{\"picks\":[{\"committeeId\":101}]}",
            ["duplicate committee"] = $"{{\"picks\":[{{\"committeeId\":101,\"candidateId\":{a}}},{{\"committeeId\":101,\"candidateId\":{a}}}]}}",
        };
        foreach (var (name, json) in malformed)
        {
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var resp = await s1b3.PostAsync("/api/Voting/submit", content);
            Assert.True(resp.StatusCode == HttpStatusCode.BadRequest, $"{name}: expected 400, got {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("message").GetString()), $"{name}: no message");
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(0, await db.Votes.CountAsync());
        }

        // A body without "picks" keeps the previous (no-check) behavior.
        using var noPicks = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.OK, (await s1b3.PostAsync("/api/Voting/submit", noPicks)).StatusCode);
    }
}
