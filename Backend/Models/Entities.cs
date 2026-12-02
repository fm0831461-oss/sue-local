namespace SchoolElections.Models;

// ---------------------------------------------------------------------------------------------
// dbo tables that already exist in ElsewedySchoolSysDB (read only, except AbsenceRecords)
// ---------------------------------------------------------------------------------------------

public class Account
{
    public long Id { get; set; }
    public string? NationalId { get; set; }
    public string? PasswordHash { get; set; }
    public string? Email { get; set; }
    public long? RoleId { get; set; }
    public string? FullNameEN { get; set; }
    public string? FullNameAR { get; set; }
    public bool? IsActive { get; set; }
    public long? StatusId { get; set; }
}

public class Login
{
    public long Id { get; set; }
    public long? AccountId { get; set; }
    public string? Email { get; set; }
    public string? PasswordHash { get; set; }
    public long? StatusId { get; set; }
}

public class Role
{
    public long Id { get; set; }
    public string? RoleName { get; set; }
    public int? OrderNo { get; set; }
    public string? BusinessEntity { get; set; }
}

public class AccountRole
{
    public long Id { get; set; }
    public long? RoleId { get; set; }
    public long? AccountId { get; set; }
    public string? BusinessEntityName { get; set; }
}

public class ReviewerSupervisorClassAssignment
{
    public long AccountId { get; set; }
    public long ClassId { get; set; }
    public long StatusId { get; set; }
}

public class StudentExtension
{
    public long? AccountId { get; set; }
    public long? ClassId { get; set; }
    public long? StatusId { get; set; }
}

public class TblClass
{
    public long Id { get; set; }
    public string? ClassName { get; set; }
    public long? GradeId { get; set; }
    public long? StatusId { get; set; }
}

// dbo.Status holds BOTH the committees (Leader, Co-Leader, Scientific Committee ...)
// and the phase statuses (Nomination, Voting, Closed, Announced).
public class Status
{
    public long Id { get; set; }
    public string? StatusName { get; set; }
    public string? BusinessEntity { get; set; }
    public int? OrderNo { get; set; }
}

// Replaces the old BlockedStudents table: a student with an absence record for today is
// treated as blocked (cannot log in, nominate or vote).
public class AbsenceRecord
{
    public long Id { get; set; }
    public long StudentId { get; set; }
    public long? ClassId { get; set; }
    public DateOnly? DateOfAbsence { get; set; }
    public long LecturerId { get; set; }      // column name: lectuerID
    public long SessionId { get; set; }       // column name: SessionID
    public int AbsenceTypeId { get; set; }
}

// ---------------------------------------------------------------------------------------------
// SUE schema
// ---------------------------------------------------------------------------------------------

public class Election
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool? IsActive { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? ArchivedAt { get; set; }

    // The school-wide round has no table of its own: its state lives on the election row.
    public string? SchoolStage { get; set; }
    public int? SchoolRound { get; set; }
    public DateTime? SchoolDeadline { get; set; }
    public DateTime? SchoolStageUpdatedAt { get; set; }
    public bool? SchoolAnnounced { get; set; }
    public DateTime? SchoolAnnouncedAt { get; set; }
}

// One row per (election, class, committee, round).  ClassId = NULL means the school-wide round.
public class Phase
{
    public long Id { get; set; }
    public long? ElectionId { get; set; }
    public long? ClassId { get; set; }
    public long? CommitteeId { get; set; }   // -> dbo.Status
    public long? StatusId { get; set; }      // -> dbo.Status
    public int? RoundNo { get; set; }
    public DateTime? NominationDeadline { get; set; }
    public DateTime? VotingDeadline { get; set; }
    public DateTime? VotingEndedAt { get; set; }
}

public class Candidate
{
    public long Id { get; set; }
    public long? AccountId { get; set; }
    public long? PhaseId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
    public bool IsWinner { get; set; }
}

public class Vote
{
    public long Id { get; set; }
    public long? VoterId { get; set; }
    public long? CandidateId { get; set; }
    public long? PhaseId { get; set; }
    public long? ClassId { get; set; }
    public DateTime CreatedAt { get; set; }
}
