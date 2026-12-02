using Microsoft.EntityFrameworkCore;
using SchoolElections.Models;

namespace SchoolElections.Services;

public sealed record ElectionLifecycleStatusDto(
    bool HasActiveElection,
    long? ElectionId,
    string? ElectionName,
    DateTime? CreatedAt,
    string? SchoolStage);

public interface IElectionLifecycleService
{
    Task<ElectionLifecycleStatusDto> GetStatusAsync();
    Task<(bool success, string message, ElectionLifecycleStatusDto? status)> StartNewElectionAsync();
    Task<(bool success, string message)> ResetElectionAsync();
}

public class ElectionLifecycleService : IElectionLifecycleService
{
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly IStudentService _students;
    private readonly IActiveElectionService _activeElection;

    public ElectionLifecycleService(
        AppDbContext context,
        ILookupService lookups,
        IStudentService students,
        IActiveElectionService activeElection)
    {
        _context = context;
        _lookups = lookups;
        _students = students;
        _activeElection = activeElection;
    }

    public async Task<ElectionLifecycleStatusDto> GetStatusAsync()
    {
        var active = await _context.Elections.AsNoTracking()
            .Where(e => e.IsActive == true)
            .OrderByDescending(e => e.Id)
            .FirstOrDefaultAsync();

        return active == null
            ? new ElectionLifecycleStatusDto(false, null, null, null, null)
            : new ElectionLifecycleStatusDto(true, active.Id, active.Name, active.CreatedAt, active.SchoolStage);
    }

    public async Task<(bool success, string message, ElectionLifecycleStatusDto? status)> StartNewElectionAsync()
    {
        var existing = await _context.Elections.AsNoTracking()
            .AnyAsync(e => e.IsActive == true);
        if (existing)
            return (false, "An active election already exists. Reset the current election before starting a new one.", null);

        SueLookups lk;
        try
        {
            lk = await _lookups.GetAsync();
        }
        catch (SueConfigException ex)
        {
            return (false, ex.Message, null);
        }

        var classes = await _students.ElectionClassesAsync();

        await using var tx = await _context.Database.BeginTransactionAsync();

        var election = new Election
        {
            Name = $"Student Union Election {DateTime.UtcNow.Year}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            SchoolStage = "NotStarted",
            SchoolRound = 1,
            SchoolAnnounced = false
        };

        _context.Elections.Add(election);
        await _context.SaveChangesAsync();

        var phases = new List<Phase>();
        foreach (var cls in classes)
        {
            foreach (var committee in lk.AllCommittees)
            {
                phases.Add(new Phase
                {
                    ElectionId = election.Id,
                    ClassId = cls.Id,
                    CommitteeId = committee.Id,
                    StatusId = lk.NominationId,
                    RoundNo = 1
                });
            }
        }

        if (phases.Count > 0)
        {
            _context.Phases.AddRange(phases);
            await _context.SaveChangesAsync();
        }

        await tx.CommitAsync();
        _activeElection.InvalidateCache();

        var dto = new ElectionLifecycleStatusDto(true, election.Id, election.Name, election.CreatedAt, election.SchoolStage);
        return (true, $"New election '{election.Name}' started and {phases.Count} class phases initialized.", dto);
    }

    public async Task<(bool success, string message)> ResetElectionAsync()
    {
        var active = await _context.Elections
            .Where(e => e.IsActive == true)
            .OrderByDescending(e => e.Id)
            .FirstOrDefaultAsync();

        if (active == null)
            return (false, "There is no active election to reset.");

        await using var tx = await _context.Database.BeginTransactionAsync();

        var phaseIds = await _context.Phases
            .Where(p => p.ElectionId == active.Id)
            .Select(p => p.Id)
            .ToListAsync();

        var candidateIds = phaseIds.Count == 0
            ? new List<long>()
            : await _context.Candidates
                .Where(c => c.PhaseId != null && phaseIds.Contains(c.PhaseId.Value))
                .Select(c => c.Id)
                .ToListAsync();

        // Delete in strict FK order: Vote -> Candidate -> Phase -> Election
        if (phaseIds.Count > 0 || candidateIds.Count > 0)
        {
            await _context.Votes
                .Where(v => (v.PhaseId != null && phaseIds.Contains(v.PhaseId.Value)) ||
                            (v.CandidateId != null && candidateIds.Contains(v.CandidateId.Value)))
                .ExecuteDeleteAsync();
        }

        if (phaseIds.Count > 0)
        {
            await _context.Candidates
                .Where(c => c.PhaseId != null && phaseIds.Contains(c.PhaseId.Value))
                .ExecuteDeleteAsync();

            await _context.Phases
                .Where(p => p.ElectionId == active.Id)
                .ExecuteDeleteAsync();
        }

        _context.Elections.Remove(active);
        await _context.SaveChangesAsync();

        await tx.CommitAsync();
        _activeElection.InvalidateCache();

        return (true, "Election reset successfully. All votes, candidates, phases, and election data have been removed.");
    }
}
