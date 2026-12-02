namespace SchoolElections.Services;

// Bound from the "Sue" section of appsettings.json.
public class SueOptions
{
    public const string SectionName = "Sue";

    public RolesOptions Roles { get; set; } = new();
    public List<long> AllowedTeacherIds { get; set; } = new()
    {
        7836, 7840, 7841, 7842, 7843, 7844, 7845, 7846, 7847, 7848, 7849
    };
    public CommitteeNamesOptions CommitteeNames { get; set; } = new();
    public StatusNamesOptions StatusNames { get; set; } = new();
    public AbsenceOptions Absence { get; set; } = new();
    public List<string> ExcludedClasses { get; set; } = new();
    public int TimeZoneOffsetHours { get; set; } = 2;
    public int MaxCandidatesPerCommittee { get; set; } = 5;
    public int SchoolCommitteeCapacity { get; set; } = 4;

    // "Today" for absence checks follows the school's local time, not UTC.
    public DateOnly Today() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(TimeZoneOffsetHours));
}

// The SUE roles live in dbo.Roles (BusinessEntity = 'SUE'); they are found by name, not by number.
public class RolesOptions
{
    public string BusinessEntity { get; set; } = "SUE";
    public string Student { get; set; } = "Student";
    public string Teacher { get; set; } = "Teacher";
    public string Admin { get; set; } = "Admin";
}

public class CommitteeNamesOptions
{
    public string Secretary { get; set; } = "Leader";
    public string AssistantSecretary { get; set; } = "Co-Leader";
    public List<string> Others { get; set; } = new();
}

public class StatusNamesOptions
{
    public string Nomination { get; set; } = "Nomination";
    public string Voting { get; set; } = "Voting";
    public string Closed { get; set; } = "Closed";
    public string Announced { get; set; } = "Announced";
}

public class AbsenceOptions
{
    public long SessionId { get; set; } = 1;
    public int AbsenceTypeId { get; set; } = 1;
}

// Thrown when the database does not contain something the app needs (a committee, a status ...).
public class SueConfigException : Exception
{
    public SueConfigException(string message) : base(message) { }
}

// Thrown when a database lock (DbLockService) can't be acquired in time: the election is busy with another change.
// The API answers 503 with a "try again" message (see the exception handler in Program.cs).
public class ElectionBusyException : Exception
{
    public const string UserMessage = "The election is busy right now. Please try again in a moment.";

    public ElectionBusyException(string resource) : base($"Timed out waiting for lock '{resource}'.") { }
}

// Thrown when an operation requires an active election but none exists.
public class NoActiveElectionException : InvalidOperationException
{
    public NoActiveElectionException(string message) : base(message) { }
}
