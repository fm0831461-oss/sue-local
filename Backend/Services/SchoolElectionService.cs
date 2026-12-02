using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SchoolElections.DTOs;
using SchoolElections.Models;

namespace SchoolElections.Services;

public interface ISchoolElectionService
{
    Task<SchoolRoundMeDto> GetMyStatusAsync(long studentId, long electionId);
    Task<(bool success, string message)> NominateAsync(long studentId, long electionId);
    Task<(bool success, string message)> NominateCommitteeAsync(long studentId, long electionId, long committeeId);
    Task<(bool success, string message)> VoteAsync(long studentId, long electionId, long candidateId);
    Task<(bool success, string message)> VoteCommitteesAsync(long studentId, long electionId, List<SchoolCommitteePickDto> picks);

    Task<SchoolRoundAdminStatusDto> GetAdminStatusAsync(long electionId);
    Task<(bool success, string message)> StartNominationAsync(long electionId, int minutes);
    Task<(bool success, string message)> OpenSecretaryVotingAsync(long electionId, int minutes);
    Task<(bool success, string message)> OpenAssistantNominationAsync(long electionId, int minutes);
    Task<(bool success, string message)> OpenAssistantVotingAsync(long electionId, int minutes);
    Task<(bool success, string message)> OpenCommitteesNominationAsync(long electionId, int minutes);
    Task<(bool success, string message)> AssignRemainingAsync(long electionId);
    Task<(bool success, string message)> OpenCommitteesVotingAsync(long electionId, int minutes);
    Task<(bool success, string message)> CloseVotingAsync(long electionId);
    Task<(bool success, string message)> StartRevoteAsync(long electionId, int minutes);
    Task<(bool success, string message)> BackToNominationAsync(long electionId, int minutes);
    Task<(bool success, string message)> ExtendAsync(long electionId, int minutes);
    Task<(bool success, string message)> AnnounceAsync(long electionId);
    Task AutoCloseExpiredAsync(long electionId);
}

// The school-wide round: the Secretary / Assistant winners of every class compete for the school positions.
//
// Where the data lives (no extra tables):
//   * stage / round / deadline / announced  -> columns on SUE.Election
//   * a school nominee                      -> SUE.Candidate whose Phase has ClassId = NULL
//   * a school ballot                       -> SUE.Vote on the school Phase of that committee and round
//   * the winner                            -> SUE.Candidate.IsWinner
//   * who may take part (the "pool")        -> class Candidates flagged IsWinner for Leader / Co-Leader
// In the DTOs "CandidateId" is the student's account id.
public class SchoolElectionService : ISchoolElectionService
{
    private const int GraceSeconds = 60;

    private const string NotStarted = "NotStarted";
    private const string SecretaryNomination = "SecretaryNomination";
    private const string SecretaryVoting = "SecretaryVoting";
    private const string SecretaryTie = "SecretaryTie";
    private const string SecretaryDone = "SecretaryDone";
    private const string AssistantNomination = "AssistantNomination";
    private const string AssistantVoting = "AssistantVoting";
    private const string AssistantTie = "AssistantTie";
    private const string AssistantDone = "AssistantDone";
    private const string CommitteesNomination = "CommitteesNomination";
    private const string CommitteesVoting = "CommitteesVoting";
    private const string CommitteesTie = "CommitteesTie";
    private const string Done = "Done";

    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly IStudentService _students;
    private readonly IDbLockService _locks;
    private readonly SueOptions _opt;

    public SchoolElectionService(
        AppDbContext context, ILookupService lookups, IStudentService students,
        IDbLockService locks, IOptions<SueOptions> options)
    {
        _context = context;
        _lookups = lookups;
        _students = students;
        _locks = locks;
        _opt = options.Value;
    }

    // ============================================================ context

    private sealed class PoolMember
    {
        public long StudentId { get; set; }
        public long CandidateId => StudentId;       // the DTO "CandidateId" is the account id
        public string FullName { get; set; } = string.Empty;
        public string ClassName { get; set; } = string.Empty;
        public string ClassRole { get; set; } = string.Empty;
        public string? Gender { get; set; }
    }

    private sealed class SchoolCand
    {
        public Candidate Entity { get; set; } = null!;
        public long CommitteeId { get; set; }
        public long AccountId => Entity.AccountId ?? 0;
    }

    private sealed class Ctx
    {
        public Election Elec { get; set; } = null!;
        public SueLookups Lk { get; set; } = null!;
        public List<PoolMember> Pool { get; set; } = new();
        public List<Phase> Phases { get; set; } = new();          // school phases (ClassId = NULL)
        public List<SchoolCand> Cands { get; set; } = new();      // school nominees
        public string Stage => string.IsNullOrEmpty(Elec.SchoolStage) ? NotStarted : Elec.SchoolStage!;
        public int Round => Elec.SchoolRound ?? 1;
        public DateTime? Deadline => Elec.SchoolDeadline;
        public bool Announced => Elec.SchoolAnnounced == true;

        public long? WinnerOf(long committeeId) =>
            Cands.FirstOrDefault(c => c.CommitteeId == committeeId && c.Entity.IsWinner)?.AccountId;
        public long? SecretaryWinnerId => WinnerOf(Lk.Secretary.Id);
        public long? AssistantWinnerId => WinnerOf(Lk.Assistant.Id);
        public List<PoolMember> Losers =>
            Pool.Where(p => p.StudentId != SecretaryWinnerId && p.StudentId != AssistantWinnerId).ToList();
    }

    private async Task<(Ctx? ctx, string? error)> LoadAsync(long electionId, bool readOnly = false)
    {
        var elecQuery = _context.Elections.Where(e => e.Id == electionId);
        if (readOnly) elecQuery = elecQuery.AsNoTracking();
        var elec = await elecQuery.FirstOrDefaultAsync();
        if (elec == null) return (null, "The election was not found.");

        SueLookups lk;
        try { lk = await _lookups.GetAsync(); }
        catch (SueConfigException ex) { return (null, ex.Message); }

        var ctx = new Ctx { Elec = elec, Lk = lk };
        ctx.Pool = await GetPoolAsync(electionId, lk);

        var phasesQuery = _context.Phases.Where(p => p.ElectionId == electionId && p.ClassId == null);
        if (readOnly) phasesQuery = phasesQuery.AsNoTracking();
        ctx.Phases = await phasesQuery.ToListAsync();

        var phaseIds = ctx.Phases.Where(p => p.RoundNo == 1).ToDictionary(p => p.Id, p => p.CommitteeId ?? 0);
        var phaseIdList = phaseIds.Keys.ToList();
        var candsQuery = _context.Candidates
            .Where(c => c.PhaseId != null && phaseIdList.Contains(c.PhaseId.Value) && c.Status == "Active");
        if (readOnly) candsQuery = candsQuery.AsNoTracking();
        var cands = await candsQuery.ToListAsync();
        ctx.Cands = cands.Select(c => new SchoolCand { Entity = c, CommitteeId = phaseIds[c.PhaseId!.Value] }).ToList();
        return (ctx, null);
    }

    // The class winners of Secretary and Assistant Secretary.
    private async Task<List<PoolMember>> GetPoolAsync(long electionId, SueLookups lk)
    {
        var committeeIds = new List<long> { lk.Secretary.Id, lk.Assistant.Id };

        var rows = await (
            from c in _context.Candidates.AsNoTracking()
            join p in _context.Phases.AsNoTracking() on c.PhaseId equals p.Id
            where p.ElectionId == electionId && p.ClassId != null && c.IsWinner && c.Status == "Active"
                  && p.CommitteeId != null && committeeIds.Contains(p.CommitteeId.Value) && c.AccountId != null
            select new { AccountId = c.AccountId!.Value, ClassId = p.ClassId!.Value, CommitteeId = p.CommitteeId!.Value }
        ).ToListAsync();

        if (rows.Count == 0) return new List<PoolMember>();

        var accIds = rows.Select(r => r.AccountId).Distinct().ToList();
        var classIds = rows.Select(r => r.ClassId).Distinct().ToList();

        var accounts = await _context.Accounts.AsNoTracking()
            .Where(a => accIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id);
        var classes = await _context.TblClasses.AsNoTracking()
            .Where(c => classIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.ClassName ?? "");

        return rows
            .GroupBy(r => r.AccountId)
            .Select(g => g.First())
            .Select(r =>
            {
                var acc = accounts.GetValueOrDefault(r.AccountId);
                return new PoolMember
                {
                    StudentId = r.AccountId,
                    FullName = acc?.FullNameEN ?? acc?.FullNameAR ?? "?",
                    ClassName = classes.GetValueOrDefault(r.ClassId, ""),
                    ClassRole = r.CommitteeId == lk.Secretary.Id ? "Secretary" : "Assistant Secretary",
                    Gender = _students.GenderOf(acc?.NationalId)
                };
            })
            .OrderBy(p => p.ClassName)
            .ThenBy(p => p.ClassRole)
            .ToList();
    }

    // ============================================================ helpers

    // One lock per election guards the school stage. Student submissions (nominations, votes) take it SHARED,
    // stage changes (open / close / revote / announce ...) take it EXCLUSIVE. Both are held until commit, and the
    // stage is (re)loaded only after the lock is held. Lock order: stage lock first, then the finer-grained locks.
    private static string StageLockKey(long electionId) => $"sue:stage:school:{electionId}";

    private async Task<(bool success, string message)> WithStageLockAsync(long electionId, Func<Task<(bool success, string message)>> action)
    {
        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId), mode: DbLockMode.Exclusive);
        if (stageLock == null) return (false, "The school round is busy right now. Please try again in a moment.");

        var result = await action();
        // Commit failed outcomes too: some of them persist partial state on purpose (as before, when each
        // SaveChanges committed on its own).
        await tx.CommitAsync();
        return result;
    }

    private static bool IsOpen(Ctx ctx, bool withGrace) =>
        ctx.Deadline == null || DateTime.UtcNow <= ctx.Deadline.Value.AddSeconds(withGrace ? GraceSeconds : 0);

    private static bool IsVotingStage(string s) => s == SecretaryVoting || s == AssistantVoting || s == CommitteesVoting;
    private static bool IsNominationStage(string s) => s == SecretaryNomination || s == AssistantNomination || s == CommitteesNomination;

    private static string WordFor(string? gender) => ElectionGender.PluralWord(gender);
    private static string Opposite(string gender) => ElectionGender.Opposite(gender);

    private static string? PositionOf(string stage) => stage switch
    {
        SecretaryNomination or SecretaryVoting or SecretaryTie => "Secretary",
        AssistantNomination or AssistantVoting or AssistantTie => "Assistant Secretary",
        CommitteesNomination or CommitteesVoting or CommitteesTie => "School committees",
        _ => null
    };

    private static void SetStage(Ctx ctx, string name, int round, DateTime? deadline)
    {
        ctx.Elec.SchoolStage = name;
        ctx.Elec.SchoolRound = round;
        ctx.Elec.SchoolDeadline = deadline;
        ctx.Elec.SchoolStageUpdatedAt = DateTime.UtcNow;
    }

    private static DateTime? DeadlineIn(int minutes) => minutes > 0 ? DateTime.UtcNow.AddMinutes(minutes) : null;

    private static List<PoolMember> NomineesOf(Ctx ctx, long committeeId)
    {
        var ids = ctx.Cands.Where(n => n.CommitteeId == committeeId).Select(n => n.AccountId).ToHashSet();
        return ctx.Pool.Where(p => ids.Contains(p.StudentId)).ToList();
    }

    private static SchoolBallotRowDto Row(PoolMember p, int? votes = null) => new()
    {
        CandidateId = p.CandidateId,
        FullName = p.FullName,
        ClassName = p.ClassName,
        Gender = p.Gender,
        Votes = votes
    };

    private int CapacityOf(Ctx ctx) => ctx.Lk.Others.Count == 0 ? 0 : _opt.SchoolCommitteeCapacity;

    private async Task<Phase> EnsurePhaseAsync(Ctx ctx, long committeeId, int round)
    {
        var phase = ctx.Phases.FirstOrDefault(p => p.CommitteeId == committeeId && p.RoundNo == round);
        if (phase != null) return phase;

        phase = new Phase
        {
            ElectionId = ctx.Elec.Id,
            ClassId = null,
            CommitteeId = committeeId,
            StatusId = round == 1 ? ctx.Lk.NominationId : ctx.Lk.VotingId,
            RoundNo = round
        };
        _context.Phases.Add(phase);
        await _context.SaveChangesAsync();      // the Id is needed by candidates / votes
        ctx.Phases.Add(phase);
        return phase;
    }

    private async Task AddNomineeAsync(Ctx ctx, long committeeId, long accountId)
    {
        var phase = await EnsurePhaseAsync(ctx, committeeId, 1);
        var cand = new Candidate
        {
            AccountId = accountId,
            PhaseId = phase.Id,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            IsWinner = false
        };
        _context.Candidates.Add(cand);
        ctx.Cands.Add(new SchoolCand { Entity = cand, CommitteeId = committeeId });
    }

    private async Task SetWinnerAsync(Ctx ctx, long committeeId, long accountId)
    {
        if (!ctx.Cands.Any(c => c.CommitteeId == committeeId && c.AccountId == accountId))
            await AddNomineeAsync(ctx, committeeId, accountId);   // won without being nominated (only one eligible)

        foreach (var c in ctx.Cands.Where(c => c.CommitteeId == committeeId))
            c.Entity.IsWinner = c.AccountId == accountId;
    }

    private static void ClearWinner(Ctx ctx, long committeeId)
    {
        foreach (var c in ctx.Cands.Where(c => c.CommitteeId == committeeId)) c.Entity.IsWinner = false;
    }

    // votes per student account for one committee and round
    private async Task<Dictionary<long, int>> TallyAsync(Ctx ctx, long committeeId, int round)
    {
        var phase = ctx.Phases.FirstOrDefault(p => p.CommitteeId == committeeId && p.RoundNo == round);
        if (phase == null) return new Dictionary<long, int>();

        var rows = await ElectionVoteHelpers.TallyPhaseVotesAsync(_context, phase.Id);

        var byRow = ctx.Cands.Where(c => c.CommitteeId == committeeId && c.Entity.Id != 0)
            .ToDictionary(c => c.Entity.Id, c => c.AccountId);

        var result = new Dictionary<long, int>();
        foreach (var r in rows)
            if (byRow.TryGetValue(r.Key, out var acc)) result[acc] = r.Value;
        return result;
    }

    private static List<long> StagePhaseIds(Ctx ctx, string stage, int round)
    {
        var committeeIds = stage.StartsWith("Secretary") ? new List<long> { ctx.Lk.Secretary.Id }
            : stage.StartsWith("Assistant") ? new List<long> { ctx.Lk.Assistant.Id }
            : ctx.Lk.Others.Select(o => o.Id).ToList();

        return ctx.Phases
            .Where(p => p.CommitteeId != null && committeeIds.Contains(p.CommitteeId.Value) && p.RoundNo == round)
            .Select(p => p.Id)
            .ToList();
    }

    private Task<bool> HasVotedAsync(Ctx ctx, long studentId, string stage, int round)
        => ElectionVoteHelpers.HasVoterSubmittedAsync(_context, studentId, StagePhaseIds(ctx, stage, round));

    private Task<HashSet<long>> VotedIdsAsync(Ctx ctx, string stage, int round)
        => ElectionVoteHelpers.GetVoterIdsAsync(_context, StagePhaseIds(ctx, stage, round));

    private static SchoolWinnerDto? WinnerDto(Ctx ctx, long committeeId, string position, bool onlyAnnounced)
    {
        if (onlyAnnounced && !ctx.Announced) return null;
        var id = ctx.WinnerOf(committeeId);
        if (id == null) return null;
        var p = ctx.Pool.FirstOrDefault(x => x.StudentId == id);
        if (p == null) return null;
        return new SchoolWinnerDto
        {
            Position = position,
            CandidateId = p.CandidateId,
            FullName = p.FullName,
            ClassName = p.ClassName,
            Gender = p.Gender
        };
    }

    private static List<SchoolWinnerDto> WinnersList(Ctx ctx, bool onlyAnnounced)
    {
        var list = new List<SchoolWinnerDto>();
        var sec = WinnerDto(ctx, ctx.Lk.Secretary.Id, "Secretary", onlyAnnounced);
        if (sec != null) list.Add(sec);
        var asst = WinnerDto(ctx, ctx.Lk.Assistant.Id, "Assistant Secretary", onlyAnnounced);
        if (asst != null) list.Add(asst);
        foreach (var c in ctx.Lk.Others)
        {
            var w = WinnerDto(ctx, c.Id, c.StatusName ?? "?", onlyAnnounced);
            if (w != null) list.Add(w);
        }
        return list;
    }

    private async Task<List<PoolMember>> BuildSingleBallotAsync(Ctx ctx, bool isSecretary, int round)
    {
        var committee = isSecretary ? ctx.Lk.Secretary : ctx.Lk.Assistant;
        var candidates = NomineesOf(ctx, committee.Id);

        if (!isSecretary)
        {
            var winner = ctx.Pool.FirstOrDefault(p => p.StudentId == ctx.SecretaryWinnerId);
            if (winner?.Gender == null) return new List<PoolMember>();
            candidates = candidates
                .Where(p => p.StudentId != winner.StudentId && p.Gender != null && p.Gender != winner.Gender)
                .ToList();
        }

        if (round == 2)
        {
            var first = await TallyAsync(ctx, committee.Id, 1);
            if (first.Count > 0)
            {
                var max = first.Values.Max();
                var tied = first.Where(t => t.Value == max).Select(t => t.Key).ToHashSet();
                candidates = candidates.Where(p => tied.Contains(p.StudentId)).ToList();
            }
        }
        return candidates;
    }

    private async Task<List<(Status committee, List<PoolMember> candidates)>> BuildCommitteeBallotAsync(Ctx ctx, int round)
    {
        var result = new List<(Status, List<PoolMember>)>();
        foreach (var committee in ctx.Lk.Others)
        {
            var candidates = NomineesOf(ctx, committee.Id);
            if (round == 2)
            {
                var first = await TallyAsync(ctx, committee.Id, 1);
                if (first.Count == 0) continue;
                var max = first.Values.Max();
                var tied = first.Where(t => t.Value == max).Select(t => t.Key).ToHashSet();
                if (tied.Count < 2) continue;
                candidates = candidates.Where(p => tied.Contains(p.StudentId)).ToList();
            }
            else if (candidates.Count < 2)
            {
                continue;
            }
            result.Add((committee, candidates));
        }
        return result;
    }

    // ============================================================ student

    public async Task<SchoolRoundMeDto> GetMyStatusAsync(long studentId, long electionId)
    {
        var dto = new SchoolRoundMeDto();
        var (ctx, error) = await LoadAsync(electionId, readOnly: true);
        if (ctx == null) { dto.Message = error; return dto; }

        var stage = ctx.Stage;
        dto.Stage = stage;
        dto.Round = ctx.Round;
        dto.Deadline = ctx.Deadline;
        dto.Position = PositionOf(stage);

        var me = ctx.Pool.FirstOrDefault(p => p.StudentId == studentId);
        dto.IsEligible = me != null;
        dto.MyClassName = me?.ClassName;
        dto.MyClassRole = me?.ClassRole;

        if (stage == SecretaryNomination)
        {
            dto.Nominees = NomineesOf(ctx, ctx.Lk.Secretary.Id).Select(p => Row(p)).ToList();
            if (me != null)
            {
                dto.HasNominated = dto.Nominees.Any(n => n.CandidateId == me.CandidateId);
                dto.CanNominate = !dto.HasNominated && IsOpen(ctx, false);
            }
        }
        else if (stage == AssistantNomination)
        {
            dto.Nominees = NomineesOf(ctx, ctx.Lk.Assistant.Id).Select(p => Row(p)).ToList();
            var secretaryWinner = ctx.Pool.FirstOrDefault(p => p.StudentId == ctx.SecretaryWinnerId);
            if (me != null)
            {
                dto.HasNominated = dto.Nominees.Any(n => n.CandidateId == me.CandidateId);
                var allowed = secretaryWinner?.Gender != null && me.Gender != null
                              && me.Gender != secretaryWinner.Gender && me.StudentId != secretaryWinner.StudentId;
                dto.CanNominate = allowed && !dto.HasNominated && IsOpen(ctx, false);
                if (!allowed && secretaryWinner?.Gender != null)
                    dto.NominateNote = $"The Secretary is a {(secretaryWinner.Gender == "Male" ? "boy" : "girl")}, so only the {WordFor(Opposite(secretaryWinner.Gender))} among the class winners can nominate for Assistant Secretary.";
            }
        }
        else if (stage == CommitteesNomination)
        {
            var capacity = CapacityOf(ctx);
            dto.Committees = ctx.Lk.Others.Select(c =>
            {
                var cands = NomineesOf(ctx, c.Id);
                return new SchoolCommitteeBoardDto
                {
                    CommitteeId = c.Id,
                    CommitteeName = c.StatusName ?? "?",
                    Capacity = capacity,
                    Count = cands.Count,
                    IsFull = cands.Count >= capacity,
                    Candidates = cands.Select(p => Row(p)).ToList()
                };
            }).ToList();

            if (me != null)
            {
                var wonAlready = me.StudentId == ctx.SecretaryWinnerId || me.StudentId == ctx.AssistantWinnerId;
                var mine = dto.Committees.FirstOrDefault(b => b.Candidates.Any(c => c.CandidateId == me.CandidateId));
                dto.HasNominated = mine != null;
                dto.MyCommittee = mine?.CommitteeName;
                dto.CanNominate = !wonAlready && mine == null && IsOpen(ctx, false);
                if (wonAlready)
                    dto.NominateNote = "You already won a school position, so you don't take part in the committees round.";
            }
        }
        else if (stage == SecretaryVoting || stage == AssistantVoting)
        {
            var ballot = await BuildSingleBallotAsync(ctx, stage == SecretaryVoting, ctx.Round);
            dto.Ballot = ballot.Select(p => Row(p)).ToList();
            if (me != null)
            {
                dto.HasVoted = await HasVotedAsync(ctx, studentId, stage, ctx.Round);
                dto.CanVote = !dto.HasVoted && IsOpen(ctx, true);
            }
        }
        else if (stage == CommitteesVoting)
        {
            var ballot = await BuildCommitteeBallotAsync(ctx, ctx.Round);
            dto.Committees = ballot.Select(b => new SchoolCommitteeBoardDto
            {
                CommitteeId = b.committee.Id,
                CommitteeName = b.committee.StatusName ?? "?",
                Candidates = b.candidates.Select(p => Row(p)).ToList()
            }).ToList();
            if (me != null)
            {
                dto.HasVoted = await HasVotedAsync(ctx, studentId, stage, ctx.Round);
                dto.CanVote = !dto.HasVoted && IsOpen(ctx, true);
            }
        }

        dto.Winners = WinnersList(ctx, true);
        return dto;
    }

    public async Task<(bool success, string message)> NominateAsync(long studentId, long electionId)
    {
        if (await _students.IsBlockedAsync(studentId)) return (false, "You are marked absent today, so you can't nominate.");

        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId), mode: DbLockMode.Shared);
        if (stageLock == null) return (false, "Could not process your nomination right now. Please try again.");
        await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:nominate:school:{electionId}");
        if (appLock == null) return (false, "Could not process your nomination right now. Please try again.");

        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        var stage = ctx.Stage;
        if (stage != SecretaryNomination && stage != AssistantNomination)
            return (false, "Nomination is not open right now.");
        if (!IsOpen(ctx, false)) return (false, "The nomination time is over.");

        var me = ctx.Pool.FirstOrDefault(p => p.StudentId == studentId);
        if (me == null) return (false, "Only the class Secretary and Assistant Secretary winners can take part in this round.");

        var isSecretary = stage == SecretaryNomination;
        var committee = isSecretary ? ctx.Lk.Secretary : ctx.Lk.Assistant;

        if (!isSecretary)
        {
            var winner = ctx.Pool.FirstOrDefault(p => p.StudentId == ctx.SecretaryWinnerId);
            if (winner?.Gender == null || me.Gender == null || me.Gender == winner.Gender || me.StudentId == winner.StudentId)
            {
                var word = winner?.Gender == null ? "opposite gender" : WordFor(Opposite(winner.Gender));
                return (false, $"Only the {word} among the class winners can nominate for Assistant Secretary.");
            }
        }

        if (ctx.Cands.Any(n => n.CommitteeId == committee.Id && n.AccountId == me.StudentId))
            return (false, "You have already nominated yourself.");

        await AddNomineeAsync(ctx, committee.Id, me.StudentId);
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return (true, isSecretary ? "You are now a candidate for school Secretary." : "You are now a candidate for school Assistant Secretary.");
    }

    public async Task<(bool success, string message)> NominateCommitteeAsync(long studentId, long electionId, long committeeId)
    {
        if (await _students.IsBlockedAsync(studentId)) return (false, "You are marked absent today, so you can't nominate.");

        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId), mode: DbLockMode.Shared);
        if (stageLock == null) return (false, "Could not process your nomination right now. Please try again.");
        await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:nominate:school:{electionId}");
        if (appLock == null) return (false, "Could not process your nomination right now. Please try again.");

        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        if (ctx.Stage != CommitteesNomination) return (false, "Nomination for the school committees is not open right now.");
        if (!IsOpen(ctx, false)) return (false, "The nomination time is over.");

        var me = ctx.Pool.FirstOrDefault(p => p.StudentId == studentId);
        if (me == null) return (false, "Only the class Secretary and Assistant Secretary winners can take part in this round.");
        if (me.StudentId == ctx.SecretaryWinnerId || me.StudentId == ctx.AssistantWinnerId)
            return (false, "You already won a school position, so you don't take part in the committees round.");

        var committee = ctx.Lk.Others.FirstOrDefault(c => c.Id == committeeId);
        if (committee == null) return (false, "That committee is not part of this round.");

        var otherIds = ctx.Lk.OtherIds;
        if (ctx.Cands.Any(n => n.AccountId == me.StudentId && otherIds.Contains(n.CommitteeId)))
            return (false, "You have already nominated yourself for a committee. You can't change or withdraw.");

        var capacity = CapacityOf(ctx);
        if (ctx.Cands.Count(n => n.CommitteeId == committeeId) >= capacity)
            return (false, $"{committee.StatusName} is full ({capacity} candidates). Please choose another committee.");

        await AddNomineeAsync(ctx, committeeId, me.StudentId);
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return (true, $"You are now a candidate for {committee.StatusName}.");
    }

    public async Task<(bool success, string message)> VoteAsync(long studentId, long electionId, long candidateId)
    {
        if (await _students.IsBlockedAsync(studentId)) return (false, "You are marked absent today, so you can't vote.");

        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId), mode: DbLockMode.Shared);
        if (stageLock == null) return (false, "Could not process your vote right now. Please try again.");
        await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:vote:school:{electionId}:{studentId}");
        if (appLock == null) return (false, "Could not process your vote right now. Please try again.");

        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        var stage = ctx.Stage;
        if (stage != SecretaryVoting && stage != AssistantVoting) return (false, "Voting is not open right now.");
        if (!IsOpen(ctx, true)) return (false, "The voting time is over.");
        if (ctx.Pool.All(p => p.StudentId != studentId))
            return (false, "Only the class Secretary and Assistant Secretary winners can vote in this round.");

        if (await HasVotedAsync(ctx, studentId, stage, ctx.Round)) return (false, "You have already voted.");

        var isSecretary = stage == SecretaryVoting;
        var ballot = await BuildSingleBallotAsync(ctx, isSecretary, ctx.Round);
        if (ballot.All(b => b.StudentId != candidateId)) return (false, "That person is not on the ballot.");

        var committee = isSecretary ? ctx.Lk.Secretary : ctx.Lk.Assistant;
        var phase = await EnsurePhaseAsync(ctx, committee.Id, ctx.Round);
        var candRow = ctx.Cands.First(c => c.CommitteeId == committee.Id && c.AccountId == candidateId);

        _context.Votes.Add(new Vote
        {
            VoterId = studentId,
            CandidateId = candRow.Entity.Id,
            PhaseId = phase.Id,
            ClassId = null,
            CreatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return (true, "Your vote has been submitted.");
    }

    public async Task<(bool success, string message)> VoteCommitteesAsync(long studentId, long electionId, List<SchoolCommitteePickDto> picks)
    {
        if (await _students.IsBlockedAsync(studentId)) return (false, "You are marked absent today, so you can't vote.");

        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId), mode: DbLockMode.Shared);
        if (stageLock == null) return (false, "Could not process your vote right now. Please try again.");
        await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:vote:school:{electionId}:{studentId}");
        if (appLock == null) return (false, "Could not process your vote right now. Please try again.");

        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        if (ctx.Stage != CommitteesVoting) return (false, "Voting is not open right now.");
        if (!IsOpen(ctx, true)) return (false, "The voting time is over.");
        if (ctx.Pool.All(p => p.StudentId != studentId))
            return (false, "Only the class Secretary and Assistant Secretary winners can vote in this round.");
        if (await HasVotedAsync(ctx, studentId, ctx.Stage, ctx.Round)) return (false, "You have already voted.");

        var ballot = await BuildCommitteeBallotAsync(ctx, ctx.Round);
        if (picks == null || picks.Count != ballot.Count || picks.Select(p => p.CommitteeId).Distinct().Count() != ballot.Count)
            return (false, "Please choose one candidate in every committee.");

        foreach (var b in ballot)
        {
            var pick = picks.FirstOrDefault(p => p.CommitteeId == b.committee.Id);
            if (pick == null || b.candidates.All(c => c.StudentId != pick.CandidateId))
                return (false, $"Please choose a valid candidate for {b.committee.StatusName}.");
        }

        foreach (var pick in picks)
        {
            var phase = await EnsurePhaseAsync(ctx, pick.CommitteeId, ctx.Round);
            var candRow = ctx.Cands.First(c => c.CommitteeId == pick.CommitteeId && c.AccountId == pick.CandidateId);
            _context.Votes.Add(new Vote
            {
                VoterId = studentId,
                CandidateId = candRow.Entity.Id,
                PhaseId = phase.Id,
                ClassId = null,
                CreatedAt = DateTime.UtcNow
            });
        }
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return (true, "Your votes have been submitted.");
    }

    // ============================================================ admin: status

    public async Task<SchoolRoundAdminStatusDto> GetAdminStatusAsync(long electionId)
    {
        var dto = new SchoolRoundAdminStatusDto();
        var (ctx, error) = await LoadAsync(electionId, readOnly: true);
        if (ctx == null) { dto.Message = error; return dto; }

        var stage = ctx.Stage;
        var round = ctx.Round;
        dto.Stage = stage;
        dto.Round = round;
        dto.Deadline = ctx.Deadline;
        dto.Position = PositionOf(stage);

        string CommitteeLabel(long committeeId) =>
            committeeId == ctx.Lk.Secretary.Id ? "Secretary"
            : committeeId == ctx.Lk.Assistant.Id ? "Assistant Secretary"
            : ctx.Lk.CommitteeName(committeeId);

        dto.Pool = ctx.Pool.Select(p =>
        {
            var runningFor = ctx.Cands.Where(n => n.AccountId == p.StudentId).Select(n => CommitteeLabel(n.CommitteeId)).ToList();
            return new SchoolPoolMemberDto
            {
                CandidateId = p.CandidateId,
                StudentId = p.StudentId,
                FullName = p.FullName,
                ClassName = p.ClassName,
                ClassRole = p.ClassRole,
                Gender = p.Gender,
                RunningFor = runningFor.Count == 0 ? null : string.Join(", ", runningFor)
            };
        }).ToList();

        dto.EligibleVoters = ctx.Pool.Count;
        dto.MissingGender = ctx.Pool.Count(p => p.Gender == null);

        var isSecretaryPhase = stage == SecretaryNomination || stage == SecretaryVoting || stage == SecretaryTie;
        var isAssistantPhase = stage == AssistantNomination || stage == AssistantVoting || stage == AssistantTie;

        if (isSecretaryPhase || isAssistantPhase)
        {
            var committee = isSecretaryPhase ? ctx.Lk.Secretary : ctx.Lk.Assistant;
            var ballot = await BuildSingleBallotAsync(ctx, isSecretaryPhase, round);
            Dictionary<long, int>? tally = null;
            if (!IsNominationStage(stage)) tally = await TallyAsync(ctx, committee.Id, round);

            dto.Ballot = ballot
                .Select(p => Row(p, tally?.GetValueOrDefault(p.StudentId) ?? (tally == null ? (int?)null : 0)))
                .OrderByDescending(r => r.Votes ?? 0)
                .ThenBy(r => r.FullName)
                .ToList();
        }

        var secretaryWinner = ctx.Pool.FirstOrDefault(p => p.StudentId == ctx.SecretaryWinnerId);
        if ((stage == SecretaryDone || stage == AssistantNomination) && secretaryWinner?.Gender != null)
        {
            dto.AssistantEligible = ctx.Pool
                .Where(p => p.Gender != null && p.Gender != secretaryWinner.Gender)
                .Select(p => Row(p)).ToList();
        }

        if (stage == CommitteesNomination || stage == CommitteesVoting || stage == CommitteesTie || stage == Done)
        {
            var capacity = CapacityOf(ctx);
            foreach (var c in ctx.Lk.Others)
            {
                var cands = NomineesOf(ctx, c.Id);
                var latest = new Dictionary<long, int>();
                if (stage != CommitteesNomination)
                {
                    var t1 = await TallyAsync(ctx, c.Id, 1);
                    var t2 = await TallyAsync(ctx, c.Id, 2);
                    latest = t2.Count > 0 ? t2 : t1;
                }

                dto.Committees.Add(new SchoolCommitteeBoardDto
                {
                    CommitteeId = c.Id,
                    CommitteeName = c.StatusName ?? "?",
                    Capacity = capacity,
                    Count = cands.Count,
                    IsFull = cands.Count >= capacity,
                    Candidates = cands
                        .Select(p => Row(p, stage == CommitteesNomination ? (int?)null : latest.GetValueOrDefault(p.StudentId)))
                        .OrderByDescending(r => r.Votes ?? 0)
                        .ThenBy(r => r.FullName)
                        .ToList(),
                    Winner = WinnerDto(ctx, c.Id, c.StatusName ?? "?", false)
                });
            }

            if (stage == CommitteesNomination)
            {
                var otherIds = ctx.Lk.OtherIds;
                var nominated = ctx.Cands.Where(n => otherIds.Contains(n.CommitteeId)).Select(n => n.AccountId).ToHashSet();
                dto.NotNominated = ctx.Losers
                    .Where(p => !nominated.Contains(p.StudentId))
                    .Select(p => $"{p.FullName} ({p.ClassName})").ToList();
            }
        }

        if (IsVotingStage(stage))
        {
            var votedIds = await VotedIdsAsync(ctx, stage, round);
            dto.Voted = ctx.Pool.Count(p => votedIds.Contains(p.StudentId));
            dto.NotVoted = ctx.Pool.Where(p => !votedIds.Contains(p.StudentId))
                .Select(p => $"{p.FullName} ({p.ClassName})").ToList();
        }

        dto.Winners = WinnersList(ctx, false);
        dto.Announced = stage == Done && ctx.Announced;
        return dto;
    }

    // ============================================================ admin: stage control

    private async Task<(bool success, string message)> StartNominationCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != NotStarted) return (false, "The school round has already started.");
        if (ctx.Pool.Count == 0) return (false, "No class has announced its Secretary / Assistant Secretary winner yet.");

        SetStage(ctx, SecretaryNomination, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();

        var missing = ctx.Pool.Count(p => p.Gender == null);
        var warning = missing > 0 ? $" Warning: {missing} of them have no readable national id, so their gender is unknown." : "";
        return (true, $"Nomination for school Secretary is open to the {ctx.Pool.Count} class winners.{warning}");
    }

    private async Task<(bool success, string message)> OpenSecretaryVotingCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != SecretaryNomination) return (false, "Open the Secretary nomination first.");

        var ballot = await BuildSingleBallotAsync(ctx, true, 1);
        if (ballot.Count == 0) return (false, "Nobody has nominated themselves for Secretary yet.");

        if (ballot.Count == 1)
        {
            await SetWinnerAsync(ctx, ctx.Lk.Secretary.Id, ballot[0].StudentId);
            SetStage(ctx, SecretaryDone, 1, null);
            await _context.SaveChangesAsync();
            return (true, $"Only {ballot[0].FullName} nominated, so they are the school Secretary without a vote.");
        }

        await EnsurePhaseAsync(ctx, ctx.Lk.Secretary.Id, 1);
        SetStage(ctx, SecretaryVoting, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, $"Voting for school Secretary is open ({ballot.Count} candidates).");
    }

    private async Task<(bool success, string message)> OpenAssistantNominationCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != SecretaryDone) return (false, "The school Secretary has to be decided first.");

        var winner = ctx.Pool.FirstOrDefault(p => p.StudentId == ctx.SecretaryWinnerId);
        if (winner == null) return (false, "Could not find the school Secretary winner.");
        if (winner.Gender == null)
            return (false, $"{winner.FullName} has no readable national id, so the Assistant Secretary's gender can't be decided.");

        var opposite = Opposite(winner.Gender);
        var eligible = ctx.Pool.Where(p => p.Gender == opposite).ToList();
        if (eligible.Count == 0)
            return (false, $"{winner.FullName} is the Secretary, so the Assistant must be one of the {WordFor(opposite)}, but none of the class winners is.");

        if (eligible.Count == 1)
        {
            await SetWinnerAsync(ctx, ctx.Lk.Assistant.Id, eligible[0].StudentId);
            SetStage(ctx, AssistantDone, 1, null);
            await _context.SaveChangesAsync();
            return (true, $"Only one of the {WordFor(opposite)} is eligible, so {eligible[0].FullName} is the school Assistant Secretary without a vote.");
        }

        SetStage(ctx, AssistantNomination, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, $"Nomination for school Assistant Secretary is open to the {eligible.Count} {WordFor(opposite)} among the class winners.");
    }

    private async Task<(bool success, string message)> OpenAssistantVotingCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != AssistantNomination) return (false, "Open the Assistant Secretary nomination first.");

        var ballot = await BuildSingleBallotAsync(ctx, false, 1);
        if (ballot.Count == 0) return (false, "Nobody has nominated themselves for Assistant Secretary yet.");

        if (ballot.Count == 1)
        {
            await SetWinnerAsync(ctx, ctx.Lk.Assistant.Id, ballot[0].StudentId);
            SetStage(ctx, AssistantDone, 1, null);
            await _context.SaveChangesAsync();
            return (true, $"Only {ballot[0].FullName} nominated, so they are the school Assistant Secretary without a vote.");
        }

        await EnsurePhaseAsync(ctx, ctx.Lk.Assistant.Id, 1);
        SetStage(ctx, AssistantVoting, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, $"Voting for school Assistant Secretary is open ({ballot.Count} candidates).");
    }

    private async Task<(bool success, string message)> OpenCommitteesNominationCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != AssistantDone) return (false, "The school Secretary and Assistant Secretary have to be decided first.");
        if (ctx.Lk.Others.Count == 0) return (false, "There are no other committees besides Secretary and Assistant Secretary.");
        if (ctx.Losers.Count < ctx.Lk.Others.Count)
            return (false, $"Only {ctx.Losers.Count} class winner(s) are left, so the {ctx.Lk.Others.Count} committees can't each get a candidate.");

        SetStage(ctx, CommitteesNomination, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, $"{ctx.Losers.Count} class winners can now pick one of the {ctx.Lk.Others.Count} committees (up to {CapacityOf(ctx)} candidates each, and every committee needs at least one).");
    }

    public async Task<(bool success, string message)> AssignRemainingAsync(long electionId)
    {
        // Same locks (and order) as a student nomination: otherwise a student could nominate for one committee
        // while this assigns them to another, leaving them nominated twice.
        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId), mode: DbLockMode.Shared);
        if (stageLock == null) return (false, "The school round is busy right now. Please try again in a moment.");
        await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:nominate:school:{electionId}");
        if (appLock == null) return (false, "The school round is busy right now. Please try again in a moment.");

        var result = await AssignRemainingCoreAsync(electionId);
        await tx.CommitAsync();
        return result;
    }

    private async Task<(bool success, string message)> AssignRemainingCoreAsync(long electionId)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != CommitteesNomination) return (false, "The committees nomination is not open.");

        var empty = ctx.Lk.Others.Where(c => ctx.Cands.All(n => n.CommitteeId != c.Id)).ToList();
        if (empty.Count == 0) return (false, "Every committee already has a candidate.");

        var otherIds = ctx.Lk.OtherIds;
        var nominated = ctx.Cands.Where(n => otherIds.Contains(n.CommitteeId)).Select(n => n.AccountId).ToHashSet();

        var rng = new Random();
        var waiting = ctx.Losers.Where(p => !nominated.Contains(p.StudentId)).OrderBy(_ => rng.Next()).ToList();
        if (waiting.Count < empty.Count)
            return (false, $"{empty.Count} committee(s) have no candidate but only {waiting.Count} class winner(s) are left who haven't chosen one.");

        var names = new List<string>();
        for (var i = 0; i < empty.Count; i++)
        {
            await AddNomineeAsync(ctx, empty[i].Id, waiting[i].StudentId);
            names.Add($"{waiting[i].FullName} → {empty[i].StatusName}");
        }
        await _context.SaveChangesAsync();
        return (true, $"{empty.Count} empty committee(s) got a candidate: {string.Join("; ", names)}.");
    }

    private async Task<(bool success, string message)> OpenCommitteesVotingCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != CommitteesNomination) return (false, "Open the committees nomination first.");

        var noCandidates = ctx.Lk.Others.Where(c => ctx.Cands.All(n => n.CommitteeId != c.Id)).Select(c => c.StatusName).ToList();
        if (noCandidates.Count > 0)
            return (false, $"Every committee needs at least one candidate. Still empty: {string.Join(", ", noCandidates)}. Wait for nominations, or use \"Fill empty committees automatically\".");

        var needsVote = 0;
        foreach (var committee in ctx.Lk.Others)
        {
            var candidates = NomineesOf(ctx, committee.Id);
            if (candidates.Count == 1) await SetWinnerAsync(ctx, committee.Id, candidates[0].StudentId);   // wins without a vote
            else if (candidates.Count >= 2) { needsVote++; await EnsurePhaseAsync(ctx, committee.Id, 1); }
        }

        if (needsVote == 0)
        {
            SetStage(ctx, Done, 1, null);
            await _context.SaveChangesAsync();
            return (true, "Every committee has only one candidate, so they are the heads without a vote.");
        }

        SetStage(ctx, CommitteesVoting, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, $"Voting is open for {needsVote} committee(s).");
    }

    private async Task<(bool success, string message)> CloseVotingCoreAsync(long electionId)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        var stage = ctx.Stage;
        var round = ctx.Round;
        if (!IsVotingStage(stage)) return (false, "No voting is open right now.");

        string NameOf(long id) => ctx.Pool.FirstOrDefault(p => p.StudentId == id)?.FullName ?? "?";

        if (stage == SecretaryVoting || stage == AssistantVoting)
        {
            var isSecretary = stage == SecretaryVoting;
            var committee = isSecretary ? ctx.Lk.Secretary : ctx.Lk.Assistant;
            var label = isSecretary ? "Secretary" : "Assistant Secretary";

            var tally = await TallyAsync(ctx, committee.Id, round);
            if (tally.Count == 0)
                return (false, "Nobody has voted yet, so there is nothing to close. Press \"+10 min\" to give the class winners more time to vote.");

            var top = ElectionVoteHelpers.TopCandidates(tally);

            if (top.Count == 1)
            {
                await SetWinnerAsync(ctx, committee.Id, top[0]);
                SetStage(ctx, isSecretary ? SecretaryDone : AssistantDone, round, null);
                await _context.SaveChangesAsync();
                return (true, $"{NameOf(top[0])} won school {label}.");
            }

            SetStage(ctx, isSecretary ? SecretaryTie : AssistantTie, round, null);
            await _context.SaveChangesAsync();
            var names = string.Join(", ", top.Select(NameOf));
            return (true, round == 1
                ? $"Tie for school {label} between {names}. Start a revote between them."
                : $"Still tied for school {label} after the revote ({names}). A decision is needed.");
        }

        var ballot = await BuildCommitteeBallotAsync(ctx, round);
        var winners = new List<(Status committee, long accountId)>();
        var tied = new List<string>();
        var noVotes = new List<string>();

        foreach (var b in ballot)
        {
            var tally = await TallyAsync(ctx, b.committee.Id, round);
            if (tally.Count == 0) { noVotes.Add(b.committee.StatusName ?? "?"); continue; }

            var top = ElectionVoteHelpers.TopCandidates(tally);
            if (top.Count == 1) winners.Add((b.committee, top[0]));
            else tied.Add(b.committee.StatusName ?? "?");
        }

        if (noVotes.Count > 0)
            return (false, $"Nobody has voted yet for: {string.Join(", ", noVotes)}. Press \"+10 min\" to give the class winners more time to vote.");

        foreach (var w in winners) await SetWinnerAsync(ctx, w.committee.Id, w.accountId);

        if (tied.Count == 0)
        {
            SetStage(ctx, Done, round, null);
            await _context.SaveChangesAsync();
            return (true, "All committee heads are decided.");
        }

        SetStage(ctx, CommitteesTie, round, null);
        await _context.SaveChangesAsync();
        var tiedNames = string.Join(", ", tied);
        return (true, round == 1
            ? $"Tie in: {tiedNames}. Start a revote between the tied candidates."
            : $"Still tied after the revote in: {tiedNames}. A decision is needed.");
    }

    // Every stage change runs inside one transaction holding the EXCLUSIVE school stage lock, so it waits for
    // in-flight nominations / votes (which hold the SHARED lock until they commit) and blocks new ones until it commits.
    public Task<(bool success, string message)> StartNominationAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => StartNominationCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> OpenSecretaryVotingAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => OpenSecretaryVotingCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> OpenAssistantNominationAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => OpenAssistantNominationCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> OpenAssistantVotingAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => OpenAssistantVotingCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> OpenCommitteesNominationAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => OpenCommitteesNominationCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> OpenCommitteesVotingAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => OpenCommitteesVotingCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> CloseVotingAsync(long electionId)
        => WithStageLockAsync(electionId, () => CloseVotingCoreAsync(electionId));
    public Task<(bool success, string message)> BackToNominationAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => BackToNominationCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> StartRevoteAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => StartRevoteCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> ExtendAsync(long electionId, int minutes)
        => WithStageLockAsync(electionId, () => ExtendCoreAsync(electionId, minutes));
    public Task<(bool success, string message)> AnnounceAsync(long electionId)
        => WithStageLockAsync(electionId, () => AnnounceCoreAsync(electionId));

    private async Task<(bool success, string message)> BackToNominationCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        var stage = ctx.Stage;
        if (!IsVotingStage(stage)) return (false, "Voting is not open right now.");
        if (ctx.Round != 1) return (false, "This is already the revote, so it can't go back to nomination.");

        if ((await VotedIdsAsync(ctx, stage, 1)).Count > 0)
            return (false, "Some class winners have already voted, so it can't go back to nomination.");

        string next;
        if (stage == SecretaryVoting) next = SecretaryNomination;
        else if (stage == AssistantVoting) next = AssistantNomination;
        else
        {
            next = CommitteesNomination;
            foreach (var id in ctx.Lk.OtherIds) ClearWinner(ctx, id);   // forget the committees that had won unopposed
        }

        SetStage(ctx, next, 1, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, "Back to nomination. Nobody had voted yet.");
    }

    private async Task<(bool success, string message)> StartRevoteCoreAsync(long electionId, int minutes)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);

        var stage = ctx.Stage;
        if (stage != SecretaryTie && stage != AssistantTie && stage != CommitteesTie)
            return (false, "There is no tie to revote right now.");
        if (ctx.Round != 1) return (false, "The revote already happened. Only one revote is allowed.");

        string nextStage;
        if (stage == CommitteesTie)
        {
            var ballot = await BuildCommitteeBallotAsync(ctx, 2);
            if (ballot.Count == 0) return (false, "Could not find the tied committees.");
            foreach (var b in ballot) await EnsurePhaseAsync(ctx, b.committee.Id, 2);
            nextStage = CommitteesVoting;
        }
        else
        {
            var isSecretary = stage == SecretaryTie;
            var ballot = await BuildSingleBallotAsync(ctx, isSecretary, 2);
            if (ballot.Count < 2) return (false, "Could not find the tied candidates.");
            await EnsurePhaseAsync(ctx, isSecretary ? ctx.Lk.Secretary.Id : ctx.Lk.Assistant.Id, 2);
            nextStage = isSecretary ? SecretaryVoting : AssistantVoting;
        }

        SetStage(ctx, nextStage, 2, DeadlineIn(minutes));
        await _context.SaveChangesAsync();
        return (true, "Revote started between the tied candidates only.");
    }

    private async Task<(bool success, string message)> ExtendCoreAsync(long electionId, int minutes)
    {
        if (minutes <= 0) return (false, "Minutes must be greater than 0.");

        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (!IsNominationStage(ctx.Stage) && !IsVotingStage(ctx.Stage))
            return (false, "There is no running timer to extend.");

        var now = DateTime.UtcNow;
        var baseTime = ctx.Deadline.HasValue && ctx.Deadline.Value > now ? ctx.Deadline.Value : now;
        ctx.Elec.SchoolDeadline = baseTime.AddMinutes(minutes);
        ctx.Elec.SchoolStageUpdatedAt = now;
        await _context.SaveChangesAsync();
        return (true, $"Timer extended by {minutes} minutes.");
    }

    private async Task<(bool success, string message)> AnnounceCoreAsync(long electionId)
    {
        var (ctx, error) = await LoadAsync(electionId);
        if (ctx == null) return (false, error!);
        if (ctx.Stage != Done) return (false, "All school positions have to be decided first.");
        if (ctx.SecretaryWinnerId == null || ctx.AssistantWinnerId == null)
            return (false, "The Secretary and the Assistant Secretary have to be decided first.");

        var count = ctx.Cands.Count(c => c.Entity.IsWinner);
        ctx.Elec.SchoolAnnounced = true;
        ctx.Elec.SchoolAnnouncedAt = DateTime.UtcNow;
        foreach (var p in ctx.Phases) p.StatusId = ctx.Lk.AnnouncedId;
        await _context.SaveChangesAsync();
        return (true, $"{count} school positions announced.");
    }

    public async Task AutoCloseExpiredAsync(long electionId)
    {
        var elec = await _context.Elections.AsNoTracking().FirstOrDefaultAsync(e => e.Id == electionId);
        if (elec == null) return;
        var stage = elec.SchoolStage ?? NotStarted;
        if (IsVotingStage(stage) && elec.SchoolDeadline.HasValue
            && DateTime.UtcNow > elec.SchoolDeadline.Value.AddSeconds(GraceSeconds))
            await CloseVotingAsync(electionId);
    }
}
