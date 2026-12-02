using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SchoolElections.DTOs;
using SchoolElections.Models;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

// The union Admin (called SuperAdmin inside the code, "Admin" on screen).
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "SuperAdmin")]
public class SuperAdminController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IStudentService _students;
    private readonly ILookupService _lookups;
    private readonly IElectionLifecycleService _lifecycle;
    private readonly SueOptions _opt;

    public SuperAdminController(
        AppDbContext context,
        IStudentService students,
        ILookupService lookups,
        IElectionLifecycleService lifecycle,
        IOptions<SueOptions> options)
    {
        _context = context;
        _students = students;
        _lookups = lookups;
        _lifecycle = lifecycle;
        _opt = options.Value;
    }

    [HttpGet("election-status")]
    public async Task<IActionResult> GetElectionStatus()
        => Ok(await _lifecycle.GetStatusAsync());

    [HttpPost("election/start")]
    public async Task<IActionResult> StartNewElection()
    {
        var (success, message, status) = await _lifecycle.StartNewElectionAsync();
        if (!success) return BadRequest(new { message });
        return Ok(new { message, status });
    }

    [HttpPost("election/reset")]
    public async Task<IActionResult> ResetElection()
    {
        var (success, message) = await _lifecycle.ResetElectionAsync();
        if (!success) return BadRequest(new { message });
        return Ok(new { message });
    }

    [HttpGet("overview")]
    public async Task<IActionResult> GetOverview()
    {
        var roles = await _lookups.GetRolesAsync();
        var excluded = await _context.TblClasses.AsNoTracking()
            .Where(c => c.StatusId != 1 || (c.ClassName != null && _opt.ExcludedClasses.Contains(c.ClassName)))
            .Select(c => (long?)c.Id)
            .ToListAsync();
        var absent = await _students.AbsentTodayIdsAsync();

        var totalTeachers = await _students.TeacherAccountIdsQuery(roles.TeacherId).CountAsync();
        var studentIds = _students.StudentAccountIdsQuery(roles.StudentId);

        var studentRows = await (
            from a in _context.Accounts.AsNoTracking()
            join se in _context.StudentExtensions.AsNoTracking() on a.Id equals se.AccountId
            where studentIds.Contains(a.Id) && se.ClassId != null && !excluded.Contains(se.ClassId)
            select new { a.Id, a.IsActive, ClassId = se.ClassId!.Value }
        ).ToListAsync();

        var totalStudents = studentRows.Count;
        var activeStudents = studentRows.Count(r => r.IsActive == true && !absent.Contains(r.Id));
        var countsByClass = studentRows
            .GroupBy(r => r.ClassId)
            .ToDictionary(g => g.Key, g => g.Count());

        var activeClasses = await _context.TblClasses.AsNoTracking()
            .Where(c => c.StatusId == 1 && (c.ClassName == null || !_opt.ExcludedClasses.Contains(c.ClassName)))
            .OrderBy(c => c.Id)
            .Select(c => new { c.Id, ClassName = c.ClassName ?? string.Empty })
            .ToListAsync();

        var byClass = activeClasses.Select(c => new SuperAdminClassCountDto
        {
            ClassId = c.Id,
            ClassName = c.ClassName,
            StudentCount = countsByClass.GetValueOrDefault(c.Id, 0)
        }).ToList();

        return Ok(new SuperAdminOverviewDto
        {
            TotalAdmins = totalTeachers,
            TotalStudents = totalStudents,
            ActiveStudents = activeStudents,
            InactiveStudents = totalStudents - activeStudents,
            StudentsByClass = byClass
        });
    }

    // The class teachers and the one class each of them manages.
    [HttpGet("admins")]
    public async Task<IActionResult> GetTeachers()
    {
        var teachers = await _students.TeachersAsync();
        return Ok(teachers.Select(t => new SuperAdminUserDto
        {
            UserId = t.Id,
            Username = t.Email,
            FullName = t.FullName,
            Role = "Teacher",
            ClassId = t.ClassId,
            ClassName = t.ClassName,
            IsActive = t.IsActive
        }).ToList());
    }

    [HttpGet("students")]
    public async Task<IActionResult> GetStudents()
    {
        var roles = await _lookups.GetRolesAsync();
        var absent = await _students.AbsentTodayIdsAsync();

        var studentIds = _students.StudentAccountIdsQuery(roles.StudentId);
        var students = await (
            from a in _context.Accounts.AsNoTracking()
            join se in _context.StudentExtensions.AsNoTracking() on a.Id equals se.AccountId
            join c in _context.TblClasses.AsNoTracking() on se.ClassId equals c.Id
            join l in _context.Logins.AsNoTracking() on a.Id equals l.AccountId into logins
            from l in logins.DefaultIfEmpty()
            where studentIds.Contains(a.Id)
                  && c.StatusId == 1
                  && (c.ClassName == null || !_opt.ExcludedClasses.Contains(c.ClassName))
            orderby a.FullNameEN
            select new SuperAdminUserDto
            {
                UserId = a.Id,
                Username = l != null ? (l.Email ?? string.Empty) : string.Empty,
                FullName = a.FullNameEN ?? string.Empty,
                Role = "Student",
                ClassId = se.ClassId,
                ClassName = c.ClassName,
                IsActive = a.IsActive == true
            }
        ).ToListAsync();

        foreach (var s in students)
            if (absent.Contains(s.UserId)) s.IsActive = false;

        return Ok(students);
    }
}
