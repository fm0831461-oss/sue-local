using System.ComponentModel.DataAnnotations;

namespace SchoolElections.DTOs;

// ---- auth
public class LoginRequestDto
{
    [Required]
    [StringLength(256, MinimumLength = 1)]
    public string Email { get; set; } = null!;

    [Required]
    [StringLength(256, MinimumLength = 1)]
    public string Password { get; set; } = null!;
}

public class LoginResponseDto
{
    public string Token { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public long? ClassId { get; set; }
    public string? ClassName { get; set; }
    public string FullName { get; set; } = string.Empty;
}

// ---- class round: student side
public class CommitteeStatusDto
{
    public long CommitteeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int CandidateCount { get; set; }
    public bool IsFull { get; set; }
    public bool IHaveNominatedHere { get; set; }
}

public class NominateRequestDto
{
    public long CommitteeId { get; set; }
}

public class MyNominationDto
{
    public bool HasNominated { get; set; }
    public long? CommitteeId { get; set; }
    public string? CommitteeName { get; set; }
}

public class ClassStageInfoDto
{
    public string Stage { get; set; } = string.Empty;        // Secretary | Assistant | Committees
    public string StageLabel { get; set; } = string.Empty;
    public int StageNumber { get; set; }
    public int StageCount { get; set; } = 3;
    public string Phase { get; set; } = string.Empty;         // Nomination | Voting | Closed | Announced
    public bool CanNominate { get; set; }
    public string? Note { get; set; }
    public string? SecretaryName { get; set; }
    public string? AllowedGender { get; set; }                // "boys" / "girls"
}

public class ClassWinnerDto
{
    public string CommitteeName { get; set; } = string.Empty;
    public string WinnerName { get; set; } = string.Empty;
}

public class CompetitorDto
{
    public string StudentName { get; set; } = string.Empty;
    public int? VoteCount { get; set; }
    public bool IsWinner { get; set; }
}

public class MyCompetitorsResponseDto
{
    public string CommitteeName { get; set; } = string.Empty;
    public bool IsDecided { get; set; }
    public List<CompetitorDto> Competitors { get; set; } = new();
}

// ---- voting
public class CandidateOptionDto
{
    public long CandidateId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string? SourceClassName { get; set; }
}

public class BallotCommitteeDto
{
    public long CommitteeId { get; set; }
    public string CommitteeName { get; set; } = string.Empty;
    public List<CandidateOptionDto> Candidates { get; set; } = new();
    public long? MyDraftCandidateId { get; set; }
}

public class SaveDraftRequestDto
{
    public long CommitteeId { get; set; }
    public long CandidateId { get; set; }
}

public class SubmitVoteResponseDto
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;

    // Not serialized: tells the controller to answer 409 (the saved drafts differ from what the student confirmed).
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SelectionChanged { get; set; }
}

// Optional body of POST /Voting/submit. When present, the vote is only recorded if the saved drafts are exactly
// these picks (what the confirmation dialog showed). Clients that send no body keep the old behavior.
public class SubmitVoteRequestDto
{
    public List<SaveDraftRequestDto>? Picks { get; set; }
}

// ---- admin
public class ClassOverviewDto
{
    public long ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string Phase { get; set; } = string.Empty;
    public string Stage { get; set; } = string.Empty;
    public string StageLabel { get; set; } = string.Empty;
    public int StageNumber { get; set; }
    public int TotalStudents { get; set; }
    public int VotedCount { get; set; }
    public int NotVotedCount { get; set; }
    public DateTime? NominationDeadline { get; set; }
    public DateTime? VotingDeadline { get; set; }
}

public class NonVoterDto
{
    public long StudentId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
}

public class CandidateResultDto
{
    public long CandidateId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public int VoteCount { get; set; }
    public bool IsWinner { get; set; }
}

public class CommitteeResultDto
{
    public long CommitteeId { get; set; }
    public string CommitteeName { get; set; } = string.Empty;
    public List<CandidateResultDto> Candidates { get; set; } = new();
    public bool IsTie { get; set; }
}

public class ExtendTimerRequestDto
{
    public int AdditionalMinutes { get; set; }
}

public class StudentActiveRequestDto
{
    public bool IsActive { get; set; }
}

public class ClassTurnoutDto
{
    public long ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int VotedCount { get; set; }
    public int NotVotedCount { get; set; }
}

public class TurnoutSummaryDto
{
    public int TotalStudents { get; set; }
    public int TotalVoted { get; set; }
    public int TotalNotVoted { get; set; }
    public List<ClassTurnoutDto> ByClass { get; set; } = new();
}

public class ClassStudentRowDto
{
    public long StudentId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public bool HasVoted { get; set; }
    public string? NominatedFor { get; set; }
    public bool IsBlocked { get; set; }
    public bool IsActive { get; set; }
}

// ---- analytics
public class ClassAnalyticsDto
{
    public long ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int CandidateCount { get; set; }
    public int CommitteesFilled { get; set; }
    public int TiedCommittees { get; set; }
    public int AnnouncedCommittees { get; set; }
}

public class CommitteeAnalyticsDto
{
    public long CommitteeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int TotalCandidates { get; set; }
    public int ClassesWithCandidates { get; set; }
}

public class CandidateCellDto
{
    public long ClassId { get; set; }
    public long CommitteeId { get; set; }
    public int Count { get; set; }
}

public class AdminAnalyticsDto
{
    public int TotalCandidates { get; set; }
    public int TotalStudents { get; set; }
    public int TotalCommittees { get; set; }
    public int TotalClasses { get; set; }
    public List<ClassAnalyticsDto> Classes { get; set; } = new();
    public List<CommitteeAnalyticsDto> Committees { get; set; } = new();
    public List<CandidateCellDto> Matrix { get; set; } = new();
}

public class WinnerRowDto
{
    public long CommitteeId { get; set; }
    public string CommitteeName { get; set; } = string.Empty;
    public long ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
}

public class AdminWinnersDto
{
    public List<WinnerRowDto> ClassWinners { get; set; } = new();
    public List<WinnerRowDto> SchoolWinners { get; set; } = new();
}

// ---- super admin
public class SuperAdminUserDto
{
    public long UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public long? ClassId { get; set; }
    public string? ClassName { get; set; }
    public bool IsActive { get; set; }
}

public class SuperAdminClassCountDto
{
    public long ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int StudentCount { get; set; }
}

public class SuperAdminOverviewDto
{
    public int TotalAdmins { get; set; }
    public int TotalStudents { get; set; }
    public int ActiveStudents { get; set; }
    public int InactiveStudents { get; set; }
    public List<SuperAdminClassCountDto> StudentsByClass { get; set; } = new();
}

// ---- school round
public class SchoolBallotRowDto
{
    public long CandidateId { get; set; }      // = the student's account id
    public string FullName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string? Gender { get; set; }
    public int? Votes { get; set; }
}

public class SchoolPoolMemberDto
{
    public long CandidateId { get; set; }      // = the student's account id
    public long StudentId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string ClassRole { get; set; } = string.Empty;
    public string? Gender { get; set; }
    public string? RunningFor { get; set; }
}

public class SchoolWinnerDto
{
    public string Position { get; set; } = string.Empty;
    public long CandidateId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string ClassName { get; set; } = string.Empty;
    public string? Gender { get; set; }
}

public class SchoolCommitteeBoardDto
{
    public long CommitteeId { get; set; }
    public string CommitteeName { get; set; } = string.Empty;
    public int Capacity { get; set; }
    public int Count { get; set; }
    public bool IsFull { get; set; }
    public List<SchoolBallotRowDto> Candidates { get; set; } = new();
    public SchoolWinnerDto? Winner { get; set; }
}

public class SchoolVoteRequestDto
{
    public long CandidateId { get; set; }
}

public class SchoolNominateCommitteeRequestDto
{
    public long CommitteeId { get; set; }
}

public class SchoolCommitteePickDto
{
    public long CommitteeId { get; set; }
    public long CandidateId { get; set; }
}

public class SchoolCommitteeVoteRequestDto
{
    public List<SchoolCommitteePickDto> Picks { get; set; } = new();
}

public class SchoolRoundMeDto
{
    public bool IsEligible { get; set; }
    public string? MyClassName { get; set; }
    public string? MyClassRole { get; set; }
    public string Stage { get; set; } = "NotStarted";
    public int Round { get; set; } = 1;
    public DateTime? Deadline { get; set; }
    public string? Position { get; set; }
    public bool CanNominate { get; set; }
    public bool HasNominated { get; set; }
    public string? MyCommittee { get; set; }
    public string? NominateNote { get; set; }
    public bool CanVote { get; set; }
    public bool HasVoted { get; set; }
    public List<SchoolBallotRowDto> Nominees { get; set; } = new();
    public List<SchoolBallotRowDto> Ballot { get; set; } = new();
    public List<SchoolCommitteeBoardDto> Committees { get; set; } = new();
    public List<SchoolWinnerDto> Winners { get; set; } = new();
    public string? Message { get; set; }
}

public class SchoolRoundAdminStatusDto
{
    public string Stage { get; set; } = "NotStarted";
    public int Round { get; set; } = 1;
    public DateTime? Deadline { get; set; }
    public string? Position { get; set; }
    public List<SchoolPoolMemberDto> Pool { get; set; } = new();
    public List<SchoolBallotRowDto> Ballot { get; set; } = new();
    public List<SchoolCommitteeBoardDto> Committees { get; set; } = new();
    public List<SchoolBallotRowDto> AssistantEligible { get; set; } = new();
    public int EligibleVoters { get; set; }
    public int Voted { get; set; }
    public List<string> NotVoted { get; set; } = new();
    public List<string> NotNominated { get; set; } = new();
    public int MissingGender { get; set; }
    public List<SchoolWinnerDto> Winners { get; set; } = new();
    public bool Announced { get; set; }
    public string? Message { get; set; }
}
