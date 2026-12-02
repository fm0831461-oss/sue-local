using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolElections.Common;
using SchoolElections.DTOs;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

[ApiController]
[Route("api/[controller]")]
public class SchoolElectionController : ControllerBase
{
    private readonly ISchoolElectionService _service;
    private readonly IActiveElectionService _activeElection;

    public SchoolElectionController(ISchoolElectionService service, IActiveElectionService activeElection)
    {
        _service = service;
        _activeElection = activeElection;
    }

    // ---------------- students (class winners)

    [HttpGet("me")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> Me()
        => Ok(await _service.GetMyStatusAsync(User.GetUserId(), await _activeElection.GetActiveElectionIdAsync()));

    [HttpPost("nominate")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> Nominate()
        => ToResult(await _service.NominateAsync(User.GetUserId(), await _activeElection.GetActiveElectionIdAsync()));

    [HttpPost("nominate-committee")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> NominateCommittee([FromBody] SchoolNominateCommitteeRequestDto request)
        => ToResult(await _service.NominateCommitteeAsync(User.GetUserId(), await _activeElection.GetActiveElectionIdAsync(), request.CommitteeId));

    [HttpPost("vote")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> Vote([FromBody] SchoolVoteRequestDto request)
        => ToResult(await _service.VoteAsync(User.GetUserId(), await _activeElection.GetActiveElectionIdAsync(), request.CandidateId));

    [HttpPost("vote-committees")]
    [Authorize(Roles = "Student")]
    public async Task<IActionResult> VoteCommittees([FromBody] SchoolCommitteeVoteRequestDto request)
        => ToResult(await _service.VoteCommitteesAsync(User.GetUserId(), await _activeElection.GetActiveElectionIdAsync(), request.Picks));

    // ---------------- admin (only the union Admin runs the school-wide round; teachers can watch)

    [HttpGet("admin/status")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> Status()
        => Ok(await _service.GetAdminStatusAsync(await _activeElection.GetActiveElectionIdAsync()));

    private const int MinTimerMinutes = 1;
    private const int MaxTimerMinutes = 1440;
    private const string InvalidMinutesMessage = "Minutes must be between 1 and 1440.";

    private static bool IsValidMinutes(int minutes) => minutes >= MinTimerMinutes && minutes <= MaxTimerMinutes;

    [HttpPost("admin/start-nomination")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> StartNomination([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.StartNominationAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/open-secretary-voting")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> OpenSecretaryVoting([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.OpenSecretaryVotingAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/open-assistant-nomination")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> OpenAssistantNomination([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.OpenAssistantNominationAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/open-assistant-voting")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> OpenAssistantVoting([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.OpenAssistantVotingAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/open-committees-nomination")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> OpenCommitteesNomination([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.OpenCommitteesNominationAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/assign-remaining")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> AssignRemaining()
        => ToResult(await _service.AssignRemainingAsync(await _activeElection.GetActiveElectionIdAsync()));

    [HttpPost("admin/open-committees-voting")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> OpenCommitteesVoting([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.OpenCommitteesVotingAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/close-voting")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> CloseVoting()
        => ToResult(await _service.CloseVotingAsync(await _activeElection.GetActiveElectionIdAsync()));

    [HttpPost("admin/start-revote")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> StartRevote([FromQuery] int minutes = 15)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.StartRevoteAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/back-to-nomination")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> BackToNomination([FromQuery] int minutes = 30)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.BackToNominationAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/extend")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Extend([FromQuery] int minutes = 10)
        => !IsValidMinutes(minutes) ? BadRequest(new { message = InvalidMinutesMessage })
            : ToResult(await _service.ExtendAsync(await _activeElection.GetActiveElectionIdAsync(), minutes));

    [HttpPost("admin/announce")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> Announce()
        => ToResult(await _service.AnnounceAsync(await _activeElection.GetActiveElectionIdAsync()));

    private IActionResult ToResult((bool success, string message) result)
    {
        if (!result.success) return BadRequest(new { message = result.message });
        return Ok(new { message = result.message });
    }
}
