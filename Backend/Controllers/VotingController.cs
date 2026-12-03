using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolElections.Common;
using SchoolElections.DTOs;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

// The roundType / roundNumber query strings the old front end sends are accepted but ignored:
// the current round is worked out from the class's phases.
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Student")]
public class VotingController : ControllerBase
{
    private readonly IClassElectionService _service;
    private readonly IActiveElectionService _activeElection;

    public VotingController(IClassElectionService service, IActiveElectionService activeElection)
    {
        _service = service;
        _activeElection = activeElection;
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus()
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "You are not assigned to a class." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetVotingStatusAsync(User.GetUserId(), classId.Value, electionId));
    }

    [HttpGet("ballot")]
    public async Task<IActionResult> GetBallot([FromQuery] string roundType = "Normal", [FromQuery] int roundNumber = 1)
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "You are not assigned to a class." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetBallotAsync(User.GetUserId(), classId.Value, electionId));
    }

    [HttpPut("draft")]
    public async Task<IActionResult> SaveDraft([FromBody] SaveDraftRequestDto request,
        [FromQuery] string roundType = "Normal", [FromQuery] int roundNumber = 1)
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "You are not assigned to a class." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();

        var (success, message) = await _service.SaveDraftAsync(User.GetUserId(), classId.Value, electionId, request.CommitteeId, request.CandidateId);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpPost("submit")]
    public async Task<IActionResult> Submit(
        [FromBody] SubmitVoteRequestDto? request = null,
        [FromQuery] string roundType = "Normal", [FromQuery] int roundNumber = 1)
    {
        // No body / no "picks": the previous behavior (no check). Picks that are present must be well-formed.
        var picksError = InvalidPicksMessage(request?.Picks);
        if (picksError != null) return BadRequest(new { message = picksError });

        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "You are not assigned to a class." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();

        var expected = request?.Picks?.Select(p => (p.CommitteeId, p.CandidateId)).ToList();
        var result = await _service.SubmitAsync(User.GetUserId(), classId.Value, electionId, expected);
        if (result.SelectionChanged) return Conflict(result);
        if (!result.Success) return BadRequest(result);
        return Ok(result);
    }

    private static string? InvalidPicksMessage(List<SaveDraftRequestDto>? picks)
    {
        if (picks == null) return null;
        if (picks.Any(p => p == null || p.CommitteeId <= 0 || p.CandidateId <= 0))
            return "Each pick must name a committee and a candidate.";
        if (picks.Select(p => p.CommitteeId).Distinct().Count() != picks.Count)
            return "Each committee can only be picked once.";
        return null;
    }

    [HttpGet("has-submitted")]
    public async Task<IActionResult> HasSubmitted([FromQuery] string roundType = "Normal", [FromQuery] int roundNumber = 1)
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "You are not assigned to a class." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var submitted = await _service.HasSubmittedAsync(User.GetUserId(), classId.Value, electionId);
        return Ok(new { submitted });
    }
}
