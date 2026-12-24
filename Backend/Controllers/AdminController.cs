using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SchoolElections.Common;
using SchoolElections.DTOs;
using SchoolElections.Filters;
using SchoolElections.Models;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,SuperAdmin")] // read endpoints; every change below is Admin-only
public class AdminController : ControllerBase
{
    private readonly IClassElectionService _service;
    private readonly IActiveElectionService _activeElection;
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly SueOptions _opt;

    public AdminController(
        IClassElectionService service,
        IActiveElectionService activeElection,
        AppDbContext context,
        ILookupService lookups,
        IOptions<SueOptions> options)
    {
        _service = service;
        _activeElection = activeElection;
        _context = context;
        _lookups = lookups;
        _opt = options.Value;
    }

    [HttpGet("classes")]
    public async Task<IActionResult> GetClasses()
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var classes = await _service.GetClassesOverviewAsync(electionId);
        // a teacher only ever sees their own class
        if (User.IsAdmin()) classes = classes.Where(c => c.ClassId == User.GetAdminClassId()).ToList();
        return Ok(classes);
    }

    [HttpGet("classes/{classId}/non-voters")]
    [RequireOwnClass]
    public async Task<IActionResult> GetNonVoters(long classId, [FromQuery] string? roundType = null, [FromQuery] int? roundNumber = null)
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetNonVotersAsync(classId, electionId));
    }

    private const int MinTimerMinutes = 1;
    private const int MaxTimerMinutes = 1440;
    private const string InvalidMinutesMessage = "Minutes must be between 1 and 1440.";

    private static bool IsValidMinutes(int minutes) => minutes >= MinTimerMinutes && minutes <= MaxTimerMinutes;

    [HttpPost("classes/{classId}/advance-to-voting")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> AdvanceToVoting(long classId, [FromQuery] int minutes = 60)
    {
        if (!IsValidMinutes(minutes)) return BadRequest(new { message = InvalidMinutesMessage });

        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var deadline = DateTime.UtcNow.AddMinutes(minutes);

        var (success, message) = await _service.AdvanceToVotingAsync(classId, electionId, User.GetUserId(), deadline);
        if (!success) return BadRequest(new { message });
        return Ok(new { message, votingDeadline = new DateTimeOffset(deadline) });
    }

    [HttpPost("classes/{classId}/close-voting")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> CloseVoting(long classId)
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var (success, message) = await _service.CloseVotingAsync(classId, electionId);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpPost("classes/{classId}/reopen-voting")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> ReopenVoting(long classId, [FromQuery] int? minutes = null)
    {
        // Optional: leave it out to continue with the time that was left; send it to start a new timer.
        if (minutes.HasValue && !IsValidMinutes(minutes.Value)) return BadRequest(new { message = InvalidMinutesMessage });

        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var (success, message) = await _service.ReopenVotingAsync(classId, electionId, minutes);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpPost("classes/{classId}/start-revote")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> StartRevote(long classId, [FromQuery] int minutes = 30)
    {
        if (!IsValidMinutes(minutes)) return BadRequest(new { message = InvalidMinutesMessage });

        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var (success, message) = await _service.StartRevoteAsync(classId, electionId, minutes);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpPost("classes/{classId}/extend-timer")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> ExtendTimer(long classId, [FromBody] ExtendTimerRequestDto request)
    {
        if (!IsValidMinutes(request.AdditionalMinutes)) return BadRequest(new { message = InvalidMinutesMessage });

        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var (success, message) = await _service.ExtendTimerAsync(classId, electionId, request.AdditionalMinutes);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpGet("classes/{classId}/results")]
    [RequireOwnClass]
    public async Task<IActionResult> GetResults(long classId)
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        return Ok(await _service.GetResultsAsync(classId, electionId));
    }

    [HttpPost("classes/{classId}/announce")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> Announce(long classId)
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var (success, message) = await _service.AnnounceAsync(classId, electionId);
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpGet("classes/{classId}/students")]
    [RequireOwnClass]
    public async Task<IActionResult> GetClassStudents(long classId, [FromServices] IStudentService students)
    {
        var electionId = await _activeElection.GetActiveElectionIdOrNullAsync();
        if (electionId != null)
            return Ok(await _service.GetClassStudentsAsync(classId, electionId.Value));

        // Even before an election is created, show the class's students from dbo.StudentExtension.
        var absent = await students.AbsentTodayIdsAsync();
        var list = (await students.AllStudentsOfClassAsync(classId)).Select(s =>
        {
            var blocked = absent.Contains(s.Id);
            return new ClassStudentRowDto
            {
                StudentId = s.Id,
                FullName = s.FullName,
                Username = s.Email,
                HasVoted = false,
                NominatedFor = null,
                IsBlocked = blocked,
                IsActive = s.AccountActive && !blocked
            };
        }).ToList();
        return Ok(list);
    }

    // Class teacher can activate/deactivate a student in their own class (Account.IsActive).
    [HttpPost("classes/{classId}/students/{studentId}/active")]
    [Authorize(Roles = "Admin")]
    [RequireOwnClass]
    public async Task<IActionResult> SetStudentActive(long classId, long studentId, [FromBody] StudentActiveRequestDto request)
    {
        var roles = await _lookups.GetRolesAsync();
        var sueBe = _opt.Roles.BusinessEntity.Trim();

        var account = await (
            from a in _context.Accounts
            join se in _context.StudentExtensions on a.Id equals se.AccountId
            join ar in _context.AccountRoles on a.Id equals ar.AccountId
            where a.Id == studentId
                  && se.ClassId == classId
                  && ar.RoleId == roles.StudentId
                  && ar.BusinessEntityName != null
                  && ar.BusinessEntityName.Trim() == sueBe
            select a
        ).FirstOrDefaultAsync();

        if (account == null) return NotFound(new { message = "Student not found in your class." });

        account.IsActive = request.IsActive;
        await _context.SaveChangesAsync();
        return Ok(new { studentId, isActive = account.IsActive });
    }

    [HttpGet("turnout")]
    public async Task<IActionResult> GetTurnout([FromQuery] string? roundType = null, [FromQuery] int? roundNumber = null)
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var summary = await _service.GetTurnoutAsync(electionId);

        if (User.IsAdmin())
        {
            var mine = User.GetAdminClassId();
            summary.ByClass = summary.ByClass.Where(c => c.ClassId == mine).ToList();
            summary.TotalVoted = summary.ByClass.Sum(c => c.VotedCount);
            summary.TotalNotVoted = summary.ByClass.Sum(c => c.NotVotedCount);
            summary.TotalStudents = summary.TotalVoted + summary.TotalNotVoted;
        }
        return Ok(summary);
    }
}
