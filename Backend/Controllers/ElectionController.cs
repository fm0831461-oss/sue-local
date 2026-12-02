using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolElections.Common;
using SchoolElections.DTOs;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Student")]
public class ElectionController : ControllerBase
{
    private readonly IClassElectionService _service;
    private readonly IActiveElectionService _activeElection;

    public ElectionController(IClassElectionService service, IActiveElectionService activeElection)
    {
        _service = service;
        _activeElection = activeElection;
    }

    [HttpGet("committees")]
    public async Task<IActionResult> GetCommittees()
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "Your account has no class assigned." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetCommitteesForClassAsync(classId.Value, User.GetUserId(), electionId));
    }

    [HttpGet("stage")]
    public async Task<IActionResult> GetStage()
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "Your account has no class assigned." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetStageInfoAsync(User.GetUserId(), classId.Value, electionId));
    }

    [HttpGet("my-nomination")]
    public async Task<IActionResult> GetMyNomination()
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetMyNominationAsync(User.GetUserId(), electionId));
    }

    [HttpGet("results")]
    public async Task<IActionResult> GetResults()
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "Your account has no class assigned." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();

        var winners = await _service.GetAnnouncedWinnersAsync(classId.Value, electionId);
        if (winners == null) return Ok(new { announced = false, winners = (object?)null });
        return Ok(new { announced = true, winners });
    }

    [HttpGet("my-competitors")]
    public async Task<IActionResult> GetMyCompetitors()
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "Your account has no class assigned." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();

        var result = await _service.GetMyCompetitorsAsync(User.GetUserId(), classId.Value, electionId);
        if (result == null) return NotFound(new { message = "You haven't nominated yourself for a committee." });
        return Ok(result);
    }

    [HttpPost("nominate")]
    public async Task<IActionResult> Nominate(NominateRequestDto request)
    {
        var classId = User.GetClassId();
        if (classId == null) return BadRequest(new { message = "Your account has no class assigned." });
        var electionId = await _activeElection.GetActiveElectionIdAsync();

        var (success, message) = await _service.NominateAsync(User.GetUserId(), classId.Value, electionId, request.CommitteeId);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }
}
