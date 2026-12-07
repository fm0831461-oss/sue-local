using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using SchoolElections.DTOs;
using SchoolElections.Hubs;
using SchoolElections.Models;

namespace SchoolElections.Services;

public interface IClassElectionService
{
    // student side
    Task<ClassStageInfoDto> GetStageInfoAsync(long studentId, long classId, long electionId);
    Task<List<CommitteeStatusDto>> GetCommitteesForClassAsync(long classId, long studentId, long electionId);
    Task<(bool success, string message)> NominateAsync(long studentId, long classId, long electionId, long committeeId);
    Task<MyNominationDto> GetMyNominationAsync(long studentId, long electionId);
    Task<List<ClassWinnerDto>?> GetAnnouncedWinnersAsync(long classId, long electionId);
    Task<MyCompetitorsResponseDto?> GetMyCompetitorsAsync(long studentId, long classId, long electionId);

    Task<VotingStatusDto?> GetVotingStatusAsync(long studentId, long classId, long electionId);
    Task<List<BallotCommitteeDto>> GetBallotAsync(long studentId, long classId, long electionId);
    Task<(bool success, string message)> SaveDraftAsync(long studentId, long classId, long electionId, long committeeId, long candidateId);
    Task<SubmitVoteResponseDto> SubmitAsync(long studentId, long classId, long electionId,
        IReadOnlyList<(long committeeId, long candidateId)>? expectedPicks = null);
    Task<bool> HasSubmittedAsync(long studentId, long classId, long electionId);

    // admin side
    Task<List<ClassOverviewDto>> GetClassesOverviewAsync(long electionId);
    Task<List<NonVoterDto>> GetNonVotersAsync(long classId, long electionId);
    Task<(bool success, string message)> AdvanceToVotingAsync(long classId, long electionId, long adminId, DateTime votingDeadline);
    Task<(bool success, string message)> CloseVotingAsync(long classId, long electionId);
    Task<(bool success, string message)> ReopenVotingAsync(long classId, long electionId, int? minutes);
    Task<(bool success, string message)> StartRevoteAsync(long classId, long electionId, int minutes);
    Task<(bool success, string message)> ExtendTimerAsync(long classId, long electionId, int minutes);
    Task<List<CommitteeResultDto>> GetResultsAsync(long classId, long electionId);
    Task<(bool success, string message)> AnnounceAsync(long classId, long electionId);
    Task<TurnoutSummaryDto> GetTurnoutAsync(long electionId);
    Task<List<ClassStudentRowDto>> GetClassStudentsAsync(long classId, long electionId);

    // background timer
    Task<List<(long classId, DateTime deadline)>> GetVotingDeadlinesAsync(long electionId);
    Task CloseVotingIfStillOpenAsync(long classId, long electionId, DateTime expectedDeadline);
}

// Everything about the election inside one class.
//
// The class election has three stages, one after the other:
//   1. Secretary ("Leader")            2. Assistant Secretary ("Co-Leader", opposite gender)
//   3. The other committees
// Each (class, committee) has its own SUE.Phase row; a revote adds a new Phase row with RoundNo + 1.
// Phase.StatusId is Nomination -> Voting -> Closed -> Announced (Announced = the committee is decided).
// The "current stage" of a class is NOT stored: it is the first stage whose committees are not all Announced.
public class ClassElectionService : IClassElectionService
{
    public const string Secretary = "Secretary";
    public const string Assistant = "Assistant";
    public const string Committees = "Committees";

    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly IStudentService _students;
    private readonly IMemoryCache _cache;
    private readonly IHubContext<VotingHub> _hub;
    private readonly IDbLockService _locks;
    private readonly SueOptions _opt;
    private readonly int _closingGraceSeconds;

    public ClassElectionService(
        AppDbContext context, ILookupService lookups, IStudentService students,
        IMemoryCache cache, IHubContext<VotingHub> hub, IDbLockService locks, IOptions<SueOptions> options,
        IConfiguration config)
    {
        // Same grace the PhaseTimerBackgroundService waits after the deadline before it closes the voting.
        _closingGraceSeconds = Math.Max(0, config.GetValue<int?>("TimerSettings:ClosingGraceSeconds") ?? 60);
        _context = context;
        _lookups = lookups;
        _students = students;
        _cache = cache;
        _hub = hub;
        _locks = locks;
        _opt = options.Value;
    }

    // ============================================================ state

    private static string Label(string stage) => stage switch
    {
        Secretary => "Secretary",
        Assistant => "Assistant Secretary",
        _ => "Other committees"
    };

    private static int NumberOf(string stage) => stage == Secretary ? 1 : stage == Assistant ? 2 : 3;

    private static List<long> StageIdsOf(SueLookups lk, string stage) =>
        stage == Secretary ? new List<long> { lk.Secretary.Id }
        : stage == Assistant ? new List<long> { lk.Assistant.Id }
        : lk.Others.Select(o => o.Id).ToList();

    private static string StageOfCommittee(SueLookups lk, long committeeId) =>
        committeeId == lk.Secretary.Id ? Secretary : committeeId == lk.Assistant.Id ? Assistant : Committees;

    private sealed class ClassState
    {
        public long ElectionId { get; set; }
        public long ClassId { get; set; }
        public SueLookups Lk { get; set; } = null!;
        public List<Phase> All { get; set; } = new();
        public Dictionary<long, Phase> Current { get; set; } = new();   // committeeId -> latest round
        public string Stage { get; set; } = Secretary;
        public bool Finished { get; set; }
        public string PhaseName { get; set; } = "Nomination";
        public List<long> StageIds { get; set; } = new();
        public List<Phase> StagePhases => StageIds.Select(id => Current[id]).ToList();
    }

    private async Task<ClassState> LoadStateAsync(long electionId, long classId, bool readOnly = false)
    {
        var lk = await _lookups.GetAsync();

        var query = _context.Phases.Where(p => p.ElectionId == electionId && p.ClassId == classId);
        if (readOnly) query = query.AsNoTracking();
        var all = await query.ToListAsync();

        if (HasMissingPhases(lk, all))
        {
            await CreateMissingPhasesAsync(electionId, classId, lk);
            all = await query.ToListAsync();
        }

        return BuildState(electionId, classId, lk, all);
    }

    private static bool HasMissingPhases(SueLookups lk, List<Phase> phases) =>
        lk.AllCommittees.Any(c => phases.All(p => p.CommitteeId != c.Id));

    // Creates the missing round-1 phases of one class. Runs under a transaction-owned init lock per (election, class)
    // and re-checks after acquiring it, so concurrent first reads (dashboards, students) can't create duplicates.
    // Uses the caller's transaction when there is one (the lock is then held until the caller commits).
    private async Task CreateMissingPhasesAsync(long electionId, long classId, SueLookups lk)
    {
        var ownTx = _context.Database.CurrentTransaction == null
            ? await _context.Database.BeginTransactionAsync()
            : null;
        try
        {
            await using var initLock = await _locks.AcquireTransactionLockAsync($"sue:phase-init:{electionId}:{classId}");

            var existing = await _context.Phases.AsNoTracking()
                .Where(p => p.ElectionId == electionId && p.ClassId == classId && p.CommitteeId != null)
                .Select(p => p.CommitteeId!.Value)
                .ToListAsync();

            var added = false;
            foreach (var committee in lk.AllCommittees.Where(c => !existing.Contains(c.Id)))
            {
                _context.Phases.Add(new Phase
                {
                    ElectionId = electionId,
                    ClassId = classId,
                    CommitteeId = committee.Id,
                    StatusId = lk.NominationId,
                    RoundNo = 1
                });
                added = true;
            }
            if (added) await _context.SaveChangesAsync();
            if (ownTx != null) await ownTx.CommitAsync();
        }
        finally
        {
            if (ownTx != null) await ownTx.DisposeAsync();
        }
    }

    private async Task<Dictionary<long, ClassState>> LoadClassStatesAsync(long electionId, List<TblClass> classes)
    {
        var lk = await _lookups.GetAsync();
        var classIds = classes.Select(c => c.Id).ToList();
        if (classIds.Count == 0) return new Dictionary<long, ClassState>();

        var allPhases = await _context.Phases.AsNoTracking()
            .Where(p => p.ElectionId == electionId && p.ClassId != null && classIds.Contains(p.ClassId.Value))
            .ToListAsync();

        var byClass = classIds.ToDictionary(id => id, _ => new List<Phase>());
        foreach (var p in allPhases)
        {
            if (p.ClassId != null && byClass.TryGetValue(p.ClassId.Value, out var list))
                list.Add(p);
        }

        foreach (var cls in classes.Where(c => HasMissingPhases(lk, byClass[c.Id])))
        {
            await CreateMissingPhasesAsync(electionId, cls.Id, lk);
            byClass[cls.Id] = await _context.Phases.AsNoTracking()
                .Where(p => p.ElectionId == electionId && p.ClassId == cls.Id)
                .ToListAsync();
        }

        return classes.ToDictionary(c => c.Id, c => BuildState(electionId, c.Id, lk, byClass[c.Id]));
    }

    private static ClassState BuildState(long electionId, long classId, SueLookups lk, List<Phase> all)
    {
        var st = new ClassState { ElectionId = electionId, ClassId = classId, Lk = lk, All = all };
        st.Current = all
            .Where(p => p.CommitteeId != null)
            .GroupBy(p => p.CommitteeId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.RoundNo).First());

        st.Finished = true;
        st.Stage = Committees;
        foreach (var stage in new[] { Secretary, Assistant, Committees })
        {
            var ids = StageIdsOf(lk, stage);
            if (ids.All(id => st.Current[id].StatusId == lk.AnnouncedId)) continue;
            st.Stage = stage;
            st.Finished = false;
            break;
        }
        st.StageIds = StageIdsOf(lk, st.Stage);
        st.PhaseName = st.Finished ? "Announced" : PhaseNameOf(st);
        return st;
    }

    private static string PhaseNameOf(ClassState st)
    {
        var lk = st.Lk;
        var phases = st.StagePhases;
        if (phases.Any(p => p.StatusId == lk.VotingId)) return "Voting";
        if (phases.Any(p => p.StatusId == lk.NominationId)) return "Nomination";
        if (phases.Any(p => p.StatusId == lk.ClosedId)) return "Closed";
        return "Announced";
    }

    private sealed class CandRow
    {
        public Candidate Entity { get; set; } = null!;
        public long Id => Entity.Id;
        public long AccountId { get; set; }
        public long CommitteeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsWinner => Entity.IsWinner;
    }

    private async Task<List<CandRow>> CandidatesAsync(ClassState st, bool readOnly = false)
    {
        var phaseIds = st.All.Select(p => p.Id).ToList();
        var query = _context.Candidates
            .Where(c => c.PhaseId != null && phaseIds.Contains(c.PhaseId.Value) && c.Status == "Active");
        if (readOnly) query = query.AsNoTracking();
        var rows = await query.ToListAsync();

        var accIds = rows.Where(r => r.AccountId != null).Select(r => r.AccountId!.Value).Distinct().ToList();
        var names = await _context.Accounts.AsNoTracking()
            .Where(a => accIds.Contains(a.Id))
            .Select(a => new { a.Id, Name = a.FullNameEN ?? a.FullNameAR ?? "" })
            .ToDictionaryAsync(a => a.Id, a => a.Name);

        var phaseCommittee = st.All.ToDictionary(p => p.Id, p => p.CommitteeId ?? 0);

        return rows.Select(r => new CandRow
        {
            Entity = r,
            AccountId = r.AccountId ?? 0,
            CommitteeId = phaseCommittee[r.PhaseId!.Value],
            Name = names.GetValueOrDefault(r.AccountId ?? 0, "?")
        }).ToList();
    }

    // The newest round that actually has votes.
    private async Task<Dictionary<long, int>> AuthoritativeTallyAsync(ClassState st, long committeeId)
    {
        foreach (var p in st.All.Where(p => p.CommitteeId == committeeId).OrderByDescending(p => p.RoundNo))
        {
            var t = await ElectionVoteHelpers.TallyPhaseVotesAsync(_context, p.Id);
            if (t.Count > 0) return t;
        }
        return new Dictionary<long, int>();
    }

    // Candidates still in the race in the committee's latest round: everybody in round 1,
    // only the top-tied ones of the previous round afterwards.
    private async Task<List<long>> EligibleIdsAsync(ClassState st, long committeeId, List<CandRow> cands)
    {
        var ids = cands.Where(c => c.CommitteeId == committeeId).Select(c => c.Id).ToList();
        var phases = st.All.Where(p => p.CommitteeId == committeeId).OrderBy(p => p.RoundNo).ToList();
        for (var i = 0; i < phases.Count - 1; i++)
        {
            var t = await ElectionVoteHelpers.TallyPhaseVotesAsync(_context, phases[i].Id);
            var top = ElectionVoteHelpers.TopCandidates(t, ids);
            if (top.Count == 0) break;
            ids = top;
        }
        return ids;
    }

    // Phases whose votes count as "this round's turnout".
    private async Task<List<long>> VotePhaseIdsAsync(ClassState st)
    {
        var voting = st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId).Select(p => p.Id).ToList();
        if (voting.Count > 0) return voting;

        var ids = st.StagePhases.Select(p => p.Id).ToList();
        return await _context.Votes.AsNoTracking()
            .Where(v => v.PhaseId != null && ids.Contains(v.PhaseId.Value))
            .Select(v => v.PhaseId!.Value)
            .Distinct()
            .ToListAsync();
    }

    private Task<HashSet<long>> VotersAsync(List<long> phaseIds)
        => ElectionVoteHelpers.GetVoterIdsAsync(_context, phaseIds);

    private async Task<bool> HasCandidacyAsync(long studentId, long electionId)
    {
        return await (
            from c in _context.Candidates.AsNoTracking()
            join p in _context.Phases.AsNoTracking() on c.PhaseId equals p.Id
            where c.AccountId == studentId && c.Status == "Active" && p.ElectionId == electionId && p.ClassId != null
            select c.Id).AnyAsync();
    }

    private sealed class WinnerInfo
    {
        public long AccountId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string? Gender { get; set; }
    }

    private async Task<WinnerInfo?> SecretaryWinnerAsync(ClassState st, List<CandRow> cands)
    {
        var w = cands.FirstOrDefault(c => c.CommitteeId == st.Lk.Secretary.Id && c.IsWinner);
        if (w == null) return null;
        var student = await _students.FindStudentAsync(w.AccountId);
        return new WinnerInfo
        {
            AccountId = w.AccountId,
            FullName = w.Name,
            Gender = _students.GenderOf(student?.NationalId)
        };
    }

    private static string Opposite(string g) => ElectionGender.Opposite(g);
    private static string Word(string g) => ElectionGender.PluralWord(g);
    private static string ArticleWord(string g) => ElectionGender.SingularWithArticle(g);

    // ============================================================ student: nomination

    public async Task<ClassStageInfoDto> GetStageInfoAsync(long studentId, long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var info = new ClassStageInfoDto
        {
            Stage = st.Stage,
            StageLabel = Label(st.Stage),
            StageNumber = NumberOf(st.Stage),
            Phase = st.PhaseName
        };

        if (st.Finished || st.PhaseName != "Nomination") return info;

        var already = await HasCandidacyAsync(studentId, electionId);
        info.CanNominate = !already && !await _students.IsBlockedAsync(studentId);

        if (st.Stage == Assistant)
        {
            var cands = await CandidatesAsync(st, readOnly: true);
            var winner = await SecretaryWinnerAsync(st, cands);
            if (winner != null)
            {
                info.SecretaryName = winner.FullName;
                if (winner.Gender != null)
                {
                    var allowed = Opposite(winner.Gender);
                    info.AllowedGender = Word(allowed);
                    info.Note = $"The class Secretary is {winner.FullName} ({ArticleWord(winner.Gender)}), so only {Word(allowed)} can nominate for Assistant Secretary.";

                    var me = await _students.FindStudentAsync(studentId);
                    var mine = _students.GenderOf(me?.NationalId);
                    if (mine == null)
                    {
                        info.CanNominate = false;
                        info.Note += " Your gender could not be read from your national id, so please tell your class admin.";
                    }
                    else if (mine != allowed)
                    {
                        info.CanNominate = false;
                    }
                }
                else
                {
                    info.Note = $"The class Secretary is {winner.FullName}. Their gender could not be read, so the Assistant Secretary nomination is open to everyone.";
                }
            }
        }
        return info;
    }

    public async Task<List<CommitteeStatusDto>> GetCommitteesForClassAsync(long classId, long studentId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var cands = await CandidatesAsync(st, readOnly: true);
        var mine = cands.FirstOrDefault(c => c.AccountId == studentId)?.CommitteeId;

        return st.Lk.AllCommittees
            .Where(c => st.StageIds.Contains(c.Id))
            .Select(c =>
            {
                var count = cands.Count(x => x.CommitteeId == c.Id);
                return new CommitteeStatusDto
                {
                    CommitteeId = c.Id,
                    Name = c.StatusName ?? "?",
                    CandidateCount = count,
                    IsFull = count >= _opt.MaxCandidatesPerCommittee,
                    IHaveNominatedHere = mine == c.Id
                };
            }).ToList();
    }

    public async Task<MyNominationDto> GetMyNominationAsync(long studentId, long electionId)
    {
        var lk = await _lookups.GetAsync();
        var committeeId = await (
            from c in _context.Candidates.AsNoTracking()
            join p in _context.Phases.AsNoTracking() on c.PhaseId equals p.Id
            where c.AccountId == studentId && c.Status == "Active" && p.ElectionId == electionId && p.ClassId != null
            select p.CommitteeId).FirstOrDefaultAsync();

        if (committeeId == null) return new MyNominationDto { HasNominated = false };
        return new MyNominationDto
        {
            HasNominated = true,
            CommitteeId = committeeId,
            CommitteeName = lk.CommitteeName(committeeId)
        };
    }

    public async Task<(bool success, string message)> NominateAsync(long studentId, long classId, long electionId, long committeeId)
    {
        if (await _students.IsBlockedAsync(studentId))
            return (false, "You are marked absent today, so you can't nominate.");

        await using var tx = await _context.Database.BeginTransactionAsync();
        await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId, classId), mode: DbLockMode.Shared);
        await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:nominate:class:{electionId}:{classId}");

        var st = await LoadStateAsync(electionId, classId);
        if (st.Finished || st.PhaseName != "Nomination")
            return (false, "Nomination is not open for your class right now.");

        if (!st.StageIds.Contains(committeeId))
            return (false, $"Right now only the {Label(st.Stage)} nomination is open for your class.");

        var cands = await CandidatesAsync(st);

        if (st.Stage == Assistant)
        {
            var winner = await SecretaryWinnerAsync(st, cands);
            if (winner?.Gender != null)
            {
                var allowed = Opposite(winner.Gender);
                var me = await _students.FindStudentAsync(studentId);
                var mine = _students.GenderOf(me?.NationalId);
                if (mine == null)
                    return (false, "Your gender could not be read from your national id, so you can't be checked for Assistant Secretary. Please tell your class admin.");
                if (mine != allowed)
                    return (false, $"The class Secretary is {ArticleWord(winner.Gender)}, so only {Word(allowed)} can nominate for Assistant Secretary.");
            }
        }

        if (await HasCandidacyAsync(studentId, electionId))
            return (false, "You have already nominated yourself for a committee.");

        if (cands.Count(c => c.CommitteeId == committeeId) >= _opt.MaxCandidatesPerCommittee)
            return (false, "This committee already has the maximum number of candidates.");

        var phase = st.All.First(p => p.CommitteeId == committeeId && p.RoundNo == 1);
        _context.Candidates.Add(new Candidate
        {
            AccountId = studentId,
            PhaseId = phase.Id,
            Status = "Active",
            CreatedAt = DateTime.UtcNow,
            IsWinner = false
        });
        await _context.SaveChangesAsync();
        await tx.CommitAsync();
        return (true, "Nomination successful.");
    }

    public async Task<List<ClassWinnerDto>?> GetAnnouncedWinnersAsync(long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        if (!st.Finished) return null;

        var cands = await CandidatesAsync(st, readOnly: true);
        return st.Lk.AllCommittees
            .Select(c => new { Committee = c, Winner = cands.FirstOrDefault(x => x.CommitteeId == c.Id && x.IsWinner) })
            .Where(x => x.Winner != null)
            .Select(x => new ClassWinnerDto { CommitteeName = x.Committee.StatusName ?? "?", WinnerName = x.Winner!.Name })
            .ToList();
    }

    public async Task<MyCompetitorsResponseDto?> GetMyCompetitorsAsync(long studentId, long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var cands = await CandidatesAsync(st, readOnly: true);
        var mine = cands.FirstOrDefault(c => c.AccountId == studentId);
        if (mine == null) return null;

        // Hide vote counts and winner flags until this committee's latest phase is officially announced.
        var isAnnounced = st.Current.TryGetValue(mine.CommitteeId, out var latestPhase)
            && latestPhase.StatusId == st.Lk.AnnouncedId;
        var tally = isAnnounced ? await AuthoritativeTallyAsync(st, mine.CommitteeId) : null;
        var competitors = cands.Where(c => c.CommitteeId == mine.CommitteeId).ToList();

        return new MyCompetitorsResponseDto
        {
            CommitteeName = st.Lk.CommitteeName(mine.CommitteeId),
            IsDecided = isAnnounced && competitors.Any(c => c.IsWinner),
            Competitors = competitors.Select(c => new CompetitorDto
            {
                StudentName = c.Name,
                VoteCount = isAnnounced ? tally!.GetValueOrDefault(c.Id) : null,
                IsWinner = isAnnounced && c.IsWinner
            }).ToList()
        };
    }

    // ============================================================ student: voting

    private static string DraftKey(long studentId, long phaseId) => $"draft:{studentId}:{phaseId}";

    public async Task<VotingStatusDto?> GetVotingStatusAsync(long studentId, long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var voting = st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId).ToList();
        var round = voting.Count > 0 ? voting.Max(p => p.RoundNo ?? 1) : 1;

        DateTime? deadline = voting.Where(p => p.VotingDeadline != null).Select(p => p.VotingDeadline).Max();

        return new VotingStatusDto
        {
            Phase = st.PhaseName,
            Stage = st.Stage,
            StageLabel = Label(st.Stage),
            StageNumber = NumberOf(st.Stage),
            VotingDeadline = deadline.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(deadline.Value, DateTimeKind.Utc))
                : null,
            RoundType = round > 1 ? "Revote" : "Normal",
            RoundNumber = round,
            HasSubmittedThisRound = await HasSubmittedAsync(st, studentId)
        };
    }

    private async Task<bool> HasSubmittedAsync(ClassState st, long studentId)
    {
        var phaseIds = await VotePhaseIdsAsync(st);
        return await ElectionVoteHelpers.HasVoterSubmittedAsync(_context, studentId, phaseIds);
    }

    public async Task<bool> HasSubmittedAsync(long studentId, long classId, long electionId)
        => await HasSubmittedAsync(await LoadStateAsync(electionId, classId, readOnly: true), studentId);

    private sealed class BallotEntry
    {
        public Phase Phase { get; set; } = null!;
        public BallotCommitteeDto Dto { get; set; } = null!;
    }

    private async Task<List<BallotEntry>> BuildBallotAsync(ClassState st, long studentId)
    {
        var result = new List<BallotEntry>();
        if (st.Finished || st.PhaseName != "Voting") return result;

        var cands = await CandidatesAsync(st, readOnly: true);

        foreach (var phase in st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId))
        {
            var committeeId = phase.CommitteeId!.Value;
            var eligible = await EligibleIdsAsync(st, committeeId, cands);
            if (phase.RoundNo == 1 && eligible.Count <= 1) continue;   // nothing to choose from
            if (eligible.Count == 0) continue;

            long? draft = _cache.TryGetValue(DraftKey(studentId, phase.Id), out long d) ? d : null;

            result.Add(new BallotEntry
            {
                Phase = phase,
                Dto = new BallotCommitteeDto
                {
                    CommitteeId = committeeId,
                    CommitteeName = st.Lk.CommitteeName(committeeId),
                    MyDraftCandidateId = draft,
                    Candidates = cands
                        .Where(c => eligible.Contains(c.Id))
                        .Select(c => new CandidateOptionDto { CandidateId = c.Id, StudentName = c.Name })
                        .ToList()
                }
            });
        }
        return result;
    }

    public async Task<List<BallotCommitteeDto>> GetBallotAsync(long studentId, long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        return (await BuildBallotAsync(st, studentId)).Select(b => b.Dto).ToList();
    }

    public async Task<(bool success, string message)> SaveDraftAsync(long studentId, long classId, long electionId, long committeeId, long candidateId)
    {
        if (await _students.IsBlockedAsync(studentId))
            return (false, "You are marked absent today, so you can't vote.");

        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        if (st.PhaseName != "Voting") return (false, "Voting is not open for your class right now.");

        var entry = (await BuildBallotAsync(st, studentId)).FirstOrDefault(b => b.Dto.CommitteeId == committeeId);
        if (entry == null || !entry.Dto.Candidates.Any(c => c.CandidateId == candidateId))
            return (false, "Invalid committee or candidate for this ballot.");

        // Drafts are only a convenience (the ballot remembers the pick), so they live in memory, not in the database.
        _cache.Set(DraftKey(studentId, entry.Phase.Id), candidateId, TimeSpan.FromHours(12));
        return (true, "Saved.");
    }

    public const string SelectionChangedMessage = "Your selection changed, please review and confirm again.";

    public async Task<SubmitVoteResponseDto> SubmitAsync(long studentId, long classId, long electionId,
        IReadOnlyList<(long committeeId, long candidateId)>? expectedPicks = null)
    {
        if (await _students.IsBlockedAsync(studentId))
            return new SubmitVoteResponseDto { Success = false, Message = "You are marked absent today, so you can't vote." };

        List<(Phase phase, long candidateId)> picks;

        await using (var tx = await _context.Database.BeginTransactionAsync())
        {
            await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId, classId), mode: DbLockMode.Shared);
            await using var appLock = await _locks.AcquireTransactionLockAsync($"sue:vote:class:{electionId}:{classId}:{studentId}");

            var st = await LoadStateAsync(electionId, classId);
            if (st.PhaseName != "Voting")
                return new SubmitVoteResponseDto { Success = false, Message = "Voting is not open for your class right now." };

            // Submits are accepted until deadline + grace (the UI tells students to finish during the grace period),
            // even if the timer has not closed the voting yet.
            var deadline = st.StagePhases
                .Where(p => p.StatusId == st.Lk.VotingId && p.VotingDeadline != null)
                .Select(p => p.VotingDeadline)
                .Max();
            if (deadline.HasValue && DateTime.UtcNow > deadline.Value.AddSeconds(_closingGraceSeconds))
                return new SubmitVoteResponseDto { Success = false, Message = "The voting time is over." };

            var ballot = await BuildBallotAsync(st, studentId);
            if (ballot.Count == 0)
                return new SubmitVoteResponseDto { Success = false, Message = "There is nothing to vote on right now." };

            var phaseIds = ballot.Select(b => b.Phase.Id).ToList();
            if (await _context.Votes.AnyAsync(v => v.VoterId == studentId && v.PhaseId != null && phaseIds.Contains(v.PhaseId.Value)))
                return new SubmitVoteResponseDto { Success = false, Message = "You have already submitted your vote." };

            picks = new List<(Phase phase, long candidateId)>();
            foreach (var b in ballot)
            {
                if (_cache.TryGetValue(DraftKey(studentId, b.Phase.Id), out long cid) &&
                    b.Dto.Candidates.Any(c => c.CandidateId == cid))
                    picks.Add((b.Phase, cid));
            }

            // The client says what the student confirmed: the saved drafts must be exactly that (a late draft
            // save from another tab or a lost response could have changed them).
            if (expectedPicks != null)
            {
                var expected = expectedPicks
                    .GroupBy(p => p.committeeId)
                    .ToDictionary(g => g.Key, g => g.Select(p => p.candidateId).Distinct().ToList());
                var saved = picks.ToDictionary(p => p.phase.CommitteeId!.Value, p => p.candidateId);
                var matches = expected.Count == ballot.Count && expectedPicks.Count == ballot.Count &&
                              ballot.All(b =>
                              {
                                  var committeeId = b.Dto.CommitteeId;
                                  return expected.TryGetValue(committeeId, out var wanted) && wanted.Count == 1 &&
                                         saved.TryGetValue(committeeId, out var draft) && draft == wanted[0];
                              });
                if (!matches)
                    return new SubmitVoteResponseDto { Success = false, SelectionChanged = true, Message = SelectionChangedMessage };
            }

            if (picks.Count != ballot.Count)
                return new SubmitVoteResponseDto { Success = false, Message = $"Please pick a candidate in all {ballot.Count} committees before submitting." };

            foreach (var (phase, candidateId) in picks)
            {
                _context.Votes.Add(new Vote
                {
                    VoterId = studentId,
                    CandidateId = candidateId,
                    PhaseId = phase.Id,
                    ClassId = classId,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
        }

        foreach (var (phase, _) in picks) _cache.Remove(DraftKey(studentId, phase.Id));

        await _hub.Clients.Group("admins").SendAsync("VoteSubmitted", new { classId });
        return new SubmitVoteResponseDto { Success = true, Message = "Your vote has been submitted." };
    }

    // ============================================================ admin: overview

    private async Task<List<(TblClass Cls, ClassState State, int TotalStudents, int VotedCount)>> LoadClassTurnoutRowsAsync(long electionId)
    {
        var classes = await _students.ElectionClassesAsync();
        if (classes.Count == 0) return new List<(TblClass, ClassState, int, int)>();

        var classIds = classes.Select(c => c.Id).ToList();
        var states = await LoadClassStatesAsync(electionId, classes);
        var eligibleByClass = await _students.EligibleStudentsByClassAsync(classIds);

        var targetPhasesByClass = new Dictionary<long, List<long>>(classes.Count);
        var allTargetPhaseIds = new List<long>();
        foreach (var cls in classes)
        {
            var st = states[cls.Id];
            var voting = st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId).Select(p => p.Id).ToList();
            var target = voting.Count > 0 ? voting : st.StagePhases.Select(p => p.Id).ToList();
            targetPhasesByClass[cls.Id] = target;
            allTargetPhaseIds.AddRange(target);
        }

        var votersByPhase = new Dictionary<long, HashSet<long>>();
        if (allTargetPhaseIds.Count > 0)
        {
            var votePairs = await _context.Votes.AsNoTracking()
                .Where(v => v.PhaseId != null && allTargetPhaseIds.Contains(v.PhaseId.Value) && v.VoterId != null)
                .Select(v => new { PhaseId = v.PhaseId!.Value, VoterId = v.VoterId!.Value })
                .Distinct()
                .ToListAsync();

            foreach (var vp in votePairs)
            {
                if (!votersByPhase.TryGetValue(vp.PhaseId, out var set))
                {
                    set = new HashSet<long>();
                    votersByPhase[vp.PhaseId] = set;
                }
                set.Add(vp.VoterId);
            }
        }

        var rows = new List<(TblClass, ClassState, int, int)>(classes.Count);
        foreach (var cls in classes)
        {
            var st = states[cls.Id];
            var eligible = eligibleByClass[cls.Id];
            var voters = new HashSet<long>();
            foreach (var pid in targetPhasesByClass[cls.Id])
            {
                if (votersByPhase.TryGetValue(pid, out var phaseVoters))
                    voters.UnionWith(phaseVoters);
            }
            var voted = eligible.Count(s => voters.Contains(s.Id));
            rows.Add((cls, st, eligible.Count, voted));
        }
        return rows;
    }

    public async Task<List<ClassOverviewDto>> GetClassesOverviewAsync(long electionId)
    {
        var rows = await LoadClassTurnoutRowsAsync(electionId);
        return rows.Select(r => new ClassOverviewDto
        {
            ClassId = r.Cls.Id,
            ClassName = r.Cls.ClassName ?? $"Class {r.Cls.Id}",
            Phase = r.State.PhaseName,
            Stage = r.State.Stage,
            StageLabel = Label(r.State.Stage),
            StageNumber = NumberOf(r.State.Stage),
            TotalStudents = r.TotalStudents,
            VotedCount = r.VotedCount,
            NotVotedCount = r.TotalStudents - r.VotedCount,
            NominationDeadline = r.State.StagePhases.Max(p => p.NominationDeadline),
            VotingDeadline = r.State.StagePhases.Max(p => p.VotingDeadline)
        }).ToList();
    }

    public async Task<List<NonVoterDto>> GetNonVotersAsync(long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var voters = await VotersAsync(await VotePhaseIdsAsync(st));
        var eligible = await _students.EligibleStudentsOfClassAsync(classId);
        return eligible
            .Where(s => !voters.Contains(s.Id))
            .Select(s => new NonVoterDto { StudentId = s.Id, FullName = s.FullName, Username = s.Email })
            .ToList();
    }

    public async Task<TurnoutSummaryDto> GetTurnoutAsync(long electionId)
    {
        var summary = new TurnoutSummaryDto();
        foreach (var r in await LoadClassTurnoutRowsAsync(electionId))
        {
            summary.ByClass.Add(new ClassTurnoutDto
            {
                ClassId = r.Cls.Id,
                ClassName = r.Cls.ClassName ?? $"Class {r.Cls.Id}",
                VotedCount = r.VotedCount,
                NotVotedCount = r.TotalStudents - r.VotedCount
            });
            summary.TotalStudents += r.TotalStudents;
            summary.TotalVoted += r.VotedCount;
        }
        summary.TotalNotVoted = summary.TotalStudents - summary.TotalVoted;
        return summary;
    }

    public async Task<List<ClassStudentRowDto>> GetClassStudentsAsync(long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var cands = await CandidatesAsync(st, readOnly: true);
        var voters = await VotersAsync(await VotePhaseIdsAsync(st));
        var absent = await _students.AbsentTodayIdsAsync();

        return (await _students.AllStudentsOfClassAsync(classId)).Select(s =>
        {
            var cand = cands.FirstOrDefault(c => c.AccountId == s.Id);
            var blocked = absent.Contains(s.Id);
            return new ClassStudentRowDto
            {
                StudentId = s.Id,
                FullName = s.FullName,
                Username = s.Email,
                HasVoted = voters.Contains(s.Id),
                NominatedFor = cand == null ? null : st.Lk.CommitteeName(cand.CommitteeId),
                IsBlocked = blocked,
                IsActive = s.AccountActive && !blocked
            };
        }).ToList();
    }

    // ============================================================ admin: stage control

    // One lock per (election, class) guards the class stage. Student submissions (nominations, votes) take it SHARED,
    // stage changes (open / close / revote / extend / announce, and the timer auto-close) take it EXCLUSIVE.
    // Both are held until commit and the state is loaded only after the lock is held, so a vote can never be
    // accepted after the voting was closed or the winners were calculated.
    // Lock order: stage lock first, then the finer-grained nomination / voter locks.
    private static string StageLockKey(long electionId, long classId) => $"sue:stage:class:{electionId}:{classId}";

    private readonly List<(string group, string method, object payload)> _pendingNotifications = new();

    private void QueueNotify(string group, string method, object payload) => _pendingNotifications.Add((group, method, payload));

    private async Task<(bool success, string message)> WithStageLockAsync(long electionId, long classId, Func<Task<(bool success, string message)>> action)
    {
        _pendingNotifications.Clear();
        (bool success, string message) result;
        await using (var tx = await _context.Database.BeginTransactionAsync())
        {
            await using var stageLock = await _locks.AcquireTransactionLockAsync(StageLockKey(electionId, classId), mode: DbLockMode.Exclusive);

            result = await action();
            // Commit failed outcomes too: some of them persist partial state on purpose (e.g. clearing winners on a tie).
            await tx.CommitAsync();
        }

        // Tell the clients only after the change is committed, so their refetch sees it.
        var notifications = _pendingNotifications.ToList();
        _pendingNotifications.Clear();
        foreach (var (group, method, payload) in notifications)
            await _hub.Clients.Group(group).SendAsync(method, payload);
        return result;
    }

    public Task<(bool success, string message)> AdvanceToVotingAsync(long classId, long electionId, long adminId, DateTime votingDeadline)
        => WithStageLockAsync(electionId, classId, () => AdvanceToVotingCoreAsync(classId, electionId, adminId, votingDeadline));
    public Task<(bool success, string message)> CloseVotingAsync(long classId, long electionId)
        => WithStageLockAsync(electionId, classId, () => CloseVotingCoreAsync(classId, electionId));
    public Task<(bool success, string message)> ReopenVotingAsync(long classId, long electionId, int? minutes)
        => minutes is <= 0
            ? Task.FromResult((false, "Minutes must be greater than 0."))
            : WithStageLockAsync(electionId, classId, () => ReopenVotingCoreAsync(classId, electionId, minutes));
    public Task<(bool success, string message)> StartRevoteAsync(long classId, long electionId, int minutes)
        => minutes <= 0
            ? Task.FromResult((false, "Minutes must be greater than 0."))
            : WithStageLockAsync(electionId, classId, () => StartRevoteCoreAsync(classId, electionId, minutes));
    public Task<(bool success, string message)> ExtendTimerAsync(long classId, long electionId, int minutes)
        => minutes <= 0
            ? Task.FromResult((false, "Minutes must be greater than 0."))
            : WithStageLockAsync(electionId, classId, () => ExtendTimerCoreAsync(classId, electionId, minutes));
    public Task<(bool success, string message)> AnnounceAsync(long classId, long electionId)
        => WithStageLockAsync(electionId, classId, () => AnnounceCoreAsync(classId, electionId));

    private async Task<(bool success, string message)> AdvanceToVotingCoreAsync(long classId, long electionId, long adminId, DateTime votingDeadline)
    {
        var st = await LoadStateAsync(electionId, classId);
        if (st.Finished) return (false, "This class has already finished its election.");
        if (st.PhaseName != "Nomination") return (false, "Nomination is not open for this stage.");

        var cands = await CandidatesAsync(st);
        var needVote = new List<Phase>();
        var single = new List<Phase>();

        foreach (var id in st.StageIds)
        {
            var count = cands.Count(c => c.CommitteeId == id);
            if (count == 0)
                return (false, $"Committee '{st.Lk.CommitteeName(id)}' has no candidates yet. Voting cannot open until every committee of this stage has at least one.");
            if (count > 1) needVote.Add(st.Current[id]); else single.Add(st.Current[id]);
        }

        if (needVote.Count == 0)
            return await FinalizeStageAsync(st, false);

        var deadline = DateTime.SpecifyKind(votingDeadline, DateTimeKind.Utc);
        foreach (var p in needVote)
        {
            p.StatusId = st.Lk.VotingId;
            p.VotingDeadline = deadline;
            p.VotingEndedAt = null;
        }
        foreach (var p in single)
        {
            p.StatusId = st.Lk.ClosedId;   // one candidate: wins without a vote
        }
        await _context.SaveChangesAsync();

        QueueNotify($"class-{classId}", "VotingOpened", new { classId, votingDeadline = new DateTimeOffset(deadline) });

        return (true, $"Voting is now open for {Label(st.Stage)}.");
    }

    private async Task<(bool success, string message)> CloseVotingCoreAsync(long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId);
        var open = st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId).ToList();
        if (open.Count == 0) return (false, "Voting is not open for this class.");

        foreach (var p in open)
        {
            p.StatusId = st.Lk.ClosedId;
            p.VotingEndedAt = DateTime.UtcNow;
        }
        await _context.SaveChangesAsync();

        QueueNotify($"class-{classId}", "VotingClosed", new { classId });
        return (true, "Voting paused. Click Announce Winners when you're ready to calculate and reveal results.");
    }

    // Undoes a pause: puts the voting rounds that were closed back to Voting.
    // Without `minutes` the timer continues with the time that was left when voting was paused.
    // If the timer had already run out, `minutes` is required and starts a new timer.
    // Allowed only while the stage is paused (Closed) and not announced yet. Votes already cast are kept,
    // so students who voted can't vote twice, and the ones who missed the first window can still vote.
    private async Task<(bool success, string message)> ReopenVotingCoreAsync(long classId, long electionId, int? minutes)
    {
        if (minutes is <= 0) return (false, "Minutes must be greater than 0.");

        var st = await LoadStateAsync(electionId, classId);
        if (st.Finished || st.PhaseName != "Closed")
            return (false, "Voting can only be reopened while it is paused, before the winners are announced.");

        // Rounds that really had a vote have a deadline; a single-candidate committee never did.
        var votedPhases = st.StagePhases
            .Where(p => p.StatusId == st.Lk.ClosedId && p.VotingDeadline != null)
            .ToList();
        if (votedPhases.Count == 0) return (false, "There is no voting round to reopen.");

        // After a tie only the revote round is reopened, never the committees that were already decided.
        var latestRound = votedPhases.Max(p => p.RoundNo ?? 1);
        var toReopen = votedPhases.Where(p => (p.RoundNo ?? 1) == latestRound).ToList();

        var now = DateTime.UtcNow;
        var newDeadlines = new Dictionary<Phase, DateTime>();
        foreach (var p in toReopen)
        {
            // Time that was left when the teacher paused (zero if it had run out or the timer closed it).
            var left = p.VotingEndedAt.HasValue ? p.VotingDeadline!.Value - p.VotingEndedAt.Value : TimeSpan.Zero;
            if (minutes.HasValue) newDeadlines[p] = now.AddMinutes(minutes.Value);
            else if (left > TimeSpan.Zero) newDeadlines[p] = now + left;
            else return (false, "The voting timer had run out. Enter the minutes to reopen voting for.");
        }

        foreach (var p in toReopen)
        {
            p.StatusId = st.Lk.VotingId;
            p.VotingDeadline = newDeadlines[p];
            p.VotingEndedAt = null;
        }
        var deadline = newDeadlines.Values.Max();

        // A failed Announce may have stored winners / cleared them on a tie. The tally can change now,
        // so drop them; the next Announce recalculates everything.
        var reopened = toReopen.Select(p => p.CommitteeId!.Value).ToHashSet();
        var cands = await CandidatesAsync(st);
        foreach (var group in cands.Where(c => reopened.Contains(c.CommitteeId)).GroupBy(c => c.CommitteeId))
            SetWinner(group.ToList(), null);

        await _context.SaveChangesAsync();
        QueueNotify($"class-{classId}", "VotingOpened", new { classId, votingDeadline = new DateTimeOffset(deadline) });

        var minutesLeft = Math.Max(1, (int)Math.Ceiling((deadline - now).TotalMinutes));
        return (true, $"Voting reopened for {Label(st.Stage)}: {minutesLeft} minute(s) left.");
    }

    private async Task<(bool success, string message)> StartRevoteCoreAsync(long classId, long electionId, int minutes)
    {
        if (minutes <= 0) return (false, "Minutes must be greater than 0.");

        var st = await LoadStateAsync(electionId, classId);
        if (st.Finished || st.PhaseName != "Closed")
            return (false, "Close the voting first, then you can start a revote for a tie.");

        var cands = await CandidatesAsync(st);
        var deadline = DateTime.UtcNow.AddMinutes(minutes);
        var tied = new List<string>();

        foreach (var committeeId in st.StageIds)
        {
            var inCommittee = cands.Where(c => c.CommitteeId == committeeId).ToList();
            if (inCommittee.Count < 2 || inCommittee.Any(c => c.IsWinner)) continue;

            var tally = await AuthoritativeTallyAsync(st, committeeId);
            var top = ElectionVoteHelpers.TopCandidates(tally, inCommittee.Select(c => c.Id));
            if (top.Count < 2) continue;

            var latest = st.Current[committeeId];
            _context.Phases.Add(new Phase
            {
                ElectionId = electionId,
                ClassId = classId,
                CommitteeId = committeeId,
                StatusId = st.Lk.VotingId,
                RoundNo = latest.RoundNo + 1,
                VotingDeadline = deadline
            });
            tied.Add(st.Lk.CommitteeName(committeeId));
        }

        if (tied.Count == 0) return (false, "There is no tie to revote.");

        await _context.SaveChangesAsync();
        QueueNotify($"class-{classId}", "VotingOpened", new { classId, votingDeadline = new DateTimeOffset(deadline) });

        return (true, $"Revote started for: {string.Join(", ", tied)}.");
    }

    private async Task<(bool success, string message)> ExtendTimerCoreAsync(long classId, long electionId, int minutes)
    {
        if (minutes <= 0) return (false, "Minutes must be greater than 0.");

        var st = await LoadStateAsync(electionId, classId);
        var now = DateTime.UtcNow;

        if (st.PhaseName == "Nomination")
        {
            foreach (var p in st.StagePhases)
                p.NominationDeadline = (p.NominationDeadline.HasValue && p.NominationDeadline > now ? p.NominationDeadline.Value : now).AddMinutes(minutes);
        }
        else
        {
            var open = st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId).ToList();
            if (open.Count == 0) return (false, "There is no running timer to extend.");
            foreach (var p in open)
                p.VotingDeadline = (p.VotingDeadline.HasValue && p.VotingDeadline > now ? p.VotingDeadline.Value : now).AddMinutes(minutes);
        }

        await _context.SaveChangesAsync();
        return (true, $"Extended by {minutes} minutes.");
    }

    public async Task<List<CommitteeResultDto>> GetResultsAsync(long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId, readOnly: true);
        var cands = await CandidatesAsync(st, readOnly: true);
        var response = new List<CommitteeResultDto>();

        foreach (var committee in st.Lk.AllCommittees)
        {
            var inCommittee = cands.Where(c => c.CommitteeId == committee.Id).ToList();
            if (inCommittee.Count == 0) continue;

            var tally = await AuthoritativeTallyAsync(st, committee.Id);
            var hasWinner = inCommittee.Any(c => c.IsWinner);
            var isTie = !hasWinner && inCommittee.Count > 1 && ElectionVoteHelpers.TopCandidates(tally, inCommittee.Select(c => c.Id)).Count > 1;

            response.Add(new CommitteeResultDto
            {
                CommitteeId = committee.Id,
                CommitteeName = committee.StatusName ?? "?",
                IsTie = isTie,
                Candidates = inCommittee.Select(c => new CandidateResultDto
                {
                    CandidateId = c.Id,
                    StudentName = c.Name,
                    VoteCount = tally.GetValueOrDefault(c.Id),
                    IsWinner = c.IsWinner
                }).ToList()
            });
        }
        return response;
    }

    private async Task<(bool success, string message)> AnnounceCoreAsync(long classId, long electionId)
    {
        var st = await LoadStateAsync(electionId, classId);
        if (st.Finished || st.PhaseName != "Closed")
            return (false, "You must pause voting (Close Voting) for this class before announcing winners.");

        var cands = await CandidatesAsync(st);
        var voteNeeded = st.StageIds.Any(id => cands.Count(c => c.CommitteeId == id) > 1);
        if (voteNeeded)
        {
            var eligible = await _students.EligibleStudentsOfClassAsync(classId);
            var voters = await VotersAsync(await VotePhaseIdsAsync(st));
            var remaining = eligible.Count(s => !voters.Contains(s.Id));
            if (remaining > 0)
                return (false, $"Cannot announce results yet. {remaining} student(s) have not voted.");
        }

        return await FinalizeStageAsync(st, true);
    }

    // Decides every committee of the current stage. Returns false while something is still open (tie / no votes).
    private async Task<(bool success, string message)> FinalizeStageAsync(ClassState st, bool announceFinal)
    {
        var cands = await CandidatesAsync(st);
        var tied = new List<string>();
        var unresolved = new List<string>();

        foreach (var committeeId in st.StageIds)
        {
            var inCommittee = cands.Where(c => c.CommitteeId == committeeId).ToList();
            if (inCommittee.Count == 0) continue;

            if (inCommittee.Count == 1)
            {
                SetWinner(inCommittee, inCommittee[0].Id);
                continue;
            }

            var tally = await AuthoritativeTallyAsync(st, committeeId);
            var top = ElectionVoteHelpers.TopCandidates(tally, inCommittee.Select(c => c.Id));
            if (top.Count == 0) { unresolved.Add(st.Lk.CommitteeName(committeeId)); continue; }

            if (top.Count > 1)
            {
                SetWinner(inCommittee, null);
                tied.Add(st.Lk.CommitteeName(committeeId));
            }
            else
            {
                SetWinner(inCommittee, top[0]);
            }
        }

        await _context.SaveChangesAsync();

        if (unresolved.Count > 0)
            return (false, $"No one has voted yet in: {string.Join(", ", unresolved)}. Extend the timer and try again.");

        if (tied.Count > 0)
            return (false, $"There's a tie in: {string.Join(", ", tied)}. Start a revote for it, then announce again.");

        var lk = st.Lk;

        if (st.Stage != Committees)
        {
            foreach (var p in st.StagePhases) p.StatusId = lk.AnnouncedId;
            await _context.SaveChangesAsync();

            var message = await NextStageMessageAsync(st, cands);
            QueueNotify($"class-{st.ClassId}", "StageChanged",
                new { classId = st.ClassId, stage = st.Stage == Secretary ? Assistant : Committees });
            return (true, message);
        }

        if (!announceFinal)
        {
            foreach (var p in st.StagePhases) p.StatusId = lk.ClosedId;
            await _context.SaveChangesAsync();
            return (true, "Every committee has a single candidate, so each one wins without a vote. Click Announce Winners to publish the results.");
        }

        foreach (var p in st.StagePhases)
        {
            p.StatusId = lk.AnnouncedId;
            p.VotingEndedAt ??= DateTime.UtcNow;
        }
        await _context.SaveChangesAsync();
        return (true, "Results announced to students.");
    }

    private static void SetWinner(List<CandRow> inCommittee, long? winnerCandidateId)
    {
        foreach (var c in inCommittee) c.Entity.IsWinner = winnerCandidateId.HasValue && c.Id == winnerCandidateId.Value;
    }

    private async Task<string> NextStageMessageAsync(ClassState st, List<CandRow> cands)
    {
        if (st.Stage == Committees || st.Stage == Assistant)
            return "Secretary and Assistant Secretary are decided. Nomination for the other committees is now open.";

        var winner = await SecretaryWinnerAsync(st, cands);
        if (winner?.Gender == null)
            return $"{winner?.FullName ?? "The Secretary"} is the class Secretary, but their gender could not be read, so Assistant Secretary nomination is open to everyone.";

        var allowed = Opposite(winner.Gender);
        var eligible = (await _students.EligibleStudentsOfClassAsync(st.ClassId))
            .Count(s => s.Id != winner.AccountId && _students.GenderOf(s.NationalId) == allowed);

        var message = $"{winner.FullName} is the class Secretary ({ArticleWord(winner.Gender)}). Assistant Secretary nomination is now open to {Word(allowed)} only ({eligible} can nominate).";
        if (eligible == 0) message += " Nobody of that gender is left to nominate, so check the students' national ids.";
        return message;
    }

    // ============================================================ background timer

    public async Task<List<(long classId, DateTime deadline)>> GetVotingDeadlinesAsync(long electionId)
    {
        var lk = await _lookups.GetAsync();
        var rows = await _context.Phases.AsNoTracking()
            .Where(p => p.ElectionId == electionId && p.ClassId != null
                        && p.StatusId == lk.VotingId && p.VotingDeadline != null)
            .Select(p => new { ClassId = p.ClassId!.Value, Deadline = p.VotingDeadline!.Value })
            .ToListAsync();

        return rows.GroupBy(r => r.ClassId)
            .Select(g => (g.Key, g.Max(x => x.Deadline)))
            .ToList();
    }

    public Task CloseVotingIfStillOpenAsync(long classId, long electionId, DateTime expectedDeadline)
        => WithStageLockAsync(electionId, classId, async () =>
        {
            var st = await LoadStateAsync(electionId, classId);
            var open = st.StagePhases.Where(p => p.StatusId == st.Lk.VotingId).ToList();
            if (open.Count == 0) return (false, "Voting is not open for this class.");
            var current = open.Where(p => p.VotingDeadline != null).Max(p => p.VotingDeadline);
            if (current != expectedDeadline) return (false, "The timer was extended.");     // the admin extended the timer meanwhile
            return await CloseVotingCoreAsync(classId, electionId);
        });
}
