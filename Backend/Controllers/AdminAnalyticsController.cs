using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SchoolElections.Common;
using SchoolElections.DTOs;
using SchoolElections.Models;
using SchoolElections.Services;

namespace SchoolElections.Controllers;

[ApiController]
[Route("api/Admin/analytics")]
[Authorize(Roles = "Admin,SuperAdmin")]
public class AdminAnalyticsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly IActiveElectionService _activeElection;
    private readonly ILookupService _lookups;
    private readonly IStudentService _students;
    private readonly SueOptions _opt;

    public AdminAnalyticsController(AppDbContext context, IActiveElectionService activeElection,
        ILookupService lookups, IStudentService students, IOptions<SueOptions> options)
    {
        _context = context;
        _activeElection = activeElection;
        _lookups = lookups;
        _students = students;
        _opt = options.Value;
    }

    private sealed record CandCell(long CandidateId, long ClassId, long CommitteeId, bool IsWinner);

    [HttpGet]
    public async Task<IActionResult> GetAnalytics()
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var lk = await _lookups.GetAsync();
        var studentRole = (await _lookups.GetRolesAsync()).StudentId;
        var myClass = User.IsAdmin() ? User.GetAdminClassId() : null;   // a teacher only sees their own class

        var classes = await _students.ElectionClassesAsync();
        if (myClass != null) classes = classes.Where(c => c.Id == myClass).ToList();

        var classIds = classes.Select(c => (long?)c.Id).ToList();
        var studentIds = _students.StudentAccountIdsQuery(studentRole);
        var totalStudents = await (
            from a in _context.Accounts.AsNoTracking()
            join se in _context.StudentExtensions.AsNoTracking() on a.Id equals se.AccountId
            where studentIds.Contains(a.Id) && classIds.Contains(se.ClassId)
            select a.Id).CountAsync();
        var committees = lk.AllCommittees;

        var cells = (await (
            from c in _context.Candidates.AsNoTracking()
            join p in _context.Phases.AsNoTracking() on c.PhaseId equals p.Id
            where p.ElectionId == electionId && p.ClassId != null && p.CommitteeId != null && c.Status == "Active"
            select new { CandidateId = c.Id, ClassId = p.ClassId!.Value, CommitteeId = p.CommitteeId!.Value, c.IsWinner }
        ).ToListAsync()).Select(x => new CandCell(x.CandidateId, x.ClassId, x.CommitteeId, x.IsWinner))
            .Where(c => myClass == null || c.ClassId == myClass)
            .ToList();

        var allClassPhases = await _context.Phases.AsNoTracking()
            .Where(p => p.ElectionId == electionId && p.ClassId != null && p.CommitteeId != null)
            .ToListAsync();

        // latest round of every (class, committee)
        var phasesByKey = allClassPhases
            .GroupBy(p => (p.ClassId!.Value, p.CommitteeId!.Value))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.RoundNo).ToList());
        var latest = phasesByKey.ToDictionary(kv => kv.Key, kv => kv.Value[0]);

        var counts = cells
            .GroupBy(c => (c.ClassId, c.CommitteeId))
            .Select(g => new { g.Key.ClassId, g.Key.CommitteeId, Count = g.Count(), Won = g.Any(x => x.IsWinner), CandIds = g.Select(x => x.CandidateId).ToHashSet() })
            .ToList();

        // Determine actual vote ties for closed, contested committees with no winner yet.
        var closedContestedKeys = counts
            .Where(c => c.Count > 1 && !c.Won && latest.TryGetValue((c.ClassId, c.CommitteeId), out var p) && p.StatusId == lk.ClosedId)
            .Select(c => (c.ClassId, c.CommitteeId))
            .ToHashSet();

        var tiedKeys = new HashSet<(long ClassId, long CommitteeId)>();
        if (closedContestedKeys.Count > 0)
        {
            var closedPhaseIds = closedContestedKeys
                .SelectMany(k => phasesByKey[k].Select(p => p.Id))
                .ToList();

            var voteCounts = await _context.Votes.AsNoTracking()
                .Where(v => v.PhaseId != null && closedPhaseIds.Contains(v.PhaseId.Value) && v.CandidateId != null)
                .GroupBy(v => new { PhaseId = v.PhaseId!.Value, CandidateId = v.CandidateId!.Value })
                .Select(g => new { g.Key.PhaseId, g.Key.CandidateId, Votes = g.Count() })
                .ToListAsync();

            var votesByPhase = voteCounts
                .GroupBy(x => x.PhaseId)
                .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.CandidateId, x => x.Votes));

            foreach (var c in counts)
            {
                var key = (c.ClassId, c.CommitteeId);
                if (!closedContestedKeys.Contains(key)) continue;

                Dictionary<long, int>? tally = null;
                foreach (var p in phasesByKey[key])
                {
                    if (votesByPhase.TryGetValue(p.Id, out var t) && t.Count > 0)
                    {
                        tally = t;
                        break;
                    }
                }
                if (tally == null) continue;

                var scored = c.CandIds.Where(tally.ContainsKey).ToList();
                if (scored.Count == 0) continue;
                var max = scored.Max(id => tally[id]);
                if (scored.Count(id => tally[id] == max) > 1)
                    tiedKeys.Add(key);
            }
        }

        var dto = new AdminAnalyticsDto
        {
            TotalStudents = totalStudents,
            TotalClasses = classes.Count,
            TotalCandidates = counts.Sum(c => c.Count),
            TotalCommittees = committees.Count,
            Matrix = counts.Select(c => new CandidateCellDto { ClassId = c.ClassId, CommitteeId = c.CommitteeId, Count = c.Count }).ToList(),
            Classes = classes.Select(cls => new ClassAnalyticsDto
            {
                ClassId = cls.Id,
                ClassName = cls.ClassName ?? $"Class {cls.Id}",
                CandidateCount = counts.Where(c => c.ClassId == cls.Id).Sum(c => c.Count),
                CommitteesFilled = counts.Count(c => c.ClassId == cls.Id),
                TiedCommittees = counts.Count(c => c.ClassId == cls.Id && tiedKeys.Contains((cls.Id, c.CommitteeId))),
                AnnouncedCommittees = committees.Count(cm =>
                    latest.TryGetValue((cls.Id, cm.Id), out var p) && p.StatusId == lk.AnnouncedId)
            }).ToList(),
            Committees = committees.Select(cm => new CommitteeAnalyticsDto
            {
                CommitteeId = cm.Id,
                Name = cm.StatusName ?? "?",
                TotalCandidates = counts.Where(c => c.CommitteeId == cm.Id).Sum(c => c.Count),
                ClassesWithCandidates = counts.Count(c => c.CommitteeId == cm.Id)
            }).ToList()
        };

        return Ok(dto);
    }

    [HttpGet("winners")]
    public async Task<IActionResult> GetWinners()
    {
        var electionId = await _activeElection.GetActiveElectionIdAsync();
        var lk = await _lookups.GetAsync();
        var myClass = User.IsAdmin() ? User.GetAdminClassId() : null;
        var classNames = (await _students.ElectionClassesAsync()).ToDictionary(c => c.Id, c => c.ClassName ?? "");

        var phases = await _context.Phases.AsNoTracking().Where(p => p.ElectionId == electionId).ToListAsync();
        var phaseById = phases.ToDictionary(p => p.Id);

        var winnerRows = await (
            from c in _context.Candidates.AsNoTracking()
            join p in _context.Phases.AsNoTracking() on c.PhaseId equals p.Id
            join a in _context.Accounts.AsNoTracking() on c.AccountId equals a.Id
            join se in _context.StudentExtensions.AsNoTracking() on a.Id equals se.AccountId into studentExts
            from se in studentExts.DefaultIfEmpty()
            where p.ElectionId == electionId && c.IsWinner && c.Status == "Active"
            select new
            {
                PhaseId = p.Id,
                Name = a.FullNameEN ?? a.FullNameAR ?? "",
                StudentClassId = se != null ? se.ClassId : null
            }
        ).ToListAsync();

        var dto = new AdminWinnersDto();
        var election = await _context.Elections.AsNoTracking().FirstAsync(e => e.Id == electionId);
        var committeeOrder = lk.AllCommittees
            .Select((cm, idx) => new { cm.Id, idx })
            .ToDictionary(x => x.Id, x => x.idx);

        foreach (var w in winnerRows)
        {
            if (!phaseById.TryGetValue(w.PhaseId, out var phase) || phase.CommitteeId == null) continue;

            if (phase.ClassId != null)
            {
                if (myClass != null && phase.ClassId != myClass) continue;
                // only once the committee's latest round is announced
                var latest = phases.Where(p => p.ClassId == phase.ClassId && p.CommitteeId == phase.CommitteeId)
                    .OrderByDescending(p => p.RoundNo).First();
                if (latest.StatusId != lk.AnnouncedId) continue;

                dto.ClassWinners.Add(new WinnerRowDto
                {
                    CommitteeId = phase.CommitteeId.Value,
                    CommitteeName = lk.CommitteeName(phase.CommitteeId),
                    ClassId = phase.ClassId.Value,
                    ClassName = classNames.GetValueOrDefault(phase.ClassId.Value, ""),
                    StudentName = w.Name
                });
            }
            else if (election.SchoolAnnounced == true)
            {
                var studentClassId = w.StudentClassId ?? 0;
                dto.SchoolWinners.Add(new WinnerRowDto
                {
                    CommitteeId = phase.CommitteeId.Value,
                    CommitteeName = lk.CommitteeName(phase.CommitteeId),
                    ClassId = studentClassId,
                    ClassName = studentClassId > 0 ? classNames.GetValueOrDefault(studentClassId, "") : "",
                    StudentName = w.Name
                });
            }
        }

        dto.ClassWinners = dto.ClassWinners.OrderBy(x => x.CommitteeId).ThenBy(x => x.ClassName).ToList();
        dto.SchoolWinners = dto.SchoolWinners
            .OrderBy(x => committeeOrder.GetValueOrDefault(x.CommitteeId, int.MaxValue))
            .ThenBy(x => x.CommitteeId)
            .ToList();
        return Ok(dto);
    }
}
