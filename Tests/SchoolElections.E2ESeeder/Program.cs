using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SchoolElections.Models;
using SchoolElections.Services;

const long AbsentStudentId = 10111;
const long AbsentStudentClassId = 1;
const long AbsentStudentLecturerId = 7836;

static SueOptions LoadSueOptions()
{
    var configBuilder = new ConfigurationBuilder();
    var appSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    if (File.Exists(appSettingsPath))
        configBuilder.AddJsonFile(appSettingsPath, optional: true, reloadOnChange: false);
    configBuilder.AddEnvironmentVariables();

    var sueOpt = new SueOptions();
    configBuilder.Build().GetSection(SueOptions.SectionName).Bind(sueOpt);
    return sueOpt;
}

static async Task RefreshDateRelativeRecordsAsync(AppDbContext db, SueOptions sueOpt)
{
    var today = sueOpt.Today();
    var existing = await db.AbsenceRecords
        .Where(a => a.StudentId == AbsentStudentId)
        .ToListAsync();

    if (existing.Count == 1 &&
        existing[0].ClassId == AbsentStudentClassId &&
        existing[0].DateOfAbsence == today &&
        existing[0].LecturerId == AbsentStudentLecturerId &&
        existing[0].SessionId == sueOpt.Absence.SessionId &&
        existing[0].AbsenceTypeId == sueOpt.Absence.AbsenceTypeId)
    {
        return;
    }

    if (existing.Count > 0)
        db.AbsenceRecords.RemoveRange(existing);

    db.AbsenceRecords.Add(new AbsenceRecord
    {
        StudentId = AbsentStudentId,
        ClassId = AbsentStudentClassId,
        DateOfAbsence = today,
        LecturerId = AbsentStudentLecturerId,
        SessionId = sueOpt.Absence.SessionId,
        AbsenceTypeId = sueOpt.Absence.AbsenceTypeId
    });

    await db.SaveChangesAsync();
}

// ASP.NET Core maps more environment variables than ConnectionStrings__SchoolElectionsDB onto the configuration key
// ConnectionStrings:SchoolElectionsDB: the SQLCONNSTR_ / CUSTOMCONNSTR_ / ... prefixes, a literal "ConnectionStrings:..."
// name, other letter casings, and the DOTNET_ / ASPNETCORE_ prefixed forms. Any of them could replace the validated
// value inside the backend, so --validate-only refuses while one is present. Returns the names only, never values.
static List<string> ConnectionStringAliases()
{
    const string canonical = "ConnectionStrings__SchoolElectionsDB";
    string[] hostPrefixes = { "DOTNET_", "ASPNETCORE_" };
    string[] connPrefixes = { "SQLCONNSTR_", "SQLAZURECONNSTR_", "MYSQLCONNSTR_", "CUSTOMCONNSTR_", "POSTGRESQLCONNSTR_" };
    var aliases = new List<string>();
    foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>())
    {
        if (name == canonical) continue;
        var key = name;
        var host = hostPrefixes.FirstOrDefault(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        if (host != null) key = key[host.Length..];
        key = key.Replace("__", ":");
        var conn = connPrefixes.FirstOrDefault(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        if (conn != null) key = "ConnectionStrings:" + key[conn.Length..];
        if (string.Equals(key, "ConnectionStrings:SchoolElectionsDB", StringComparison.OrdinalIgnoreCase)) aliases.Add(name);
    }
    return aliases;
}

var connStr = Environment.GetEnvironmentVariable("ConnectionStrings__SchoolElectionsDB");
if (string.IsNullOrWhiteSpace(connStr))
{
    Console.Error.WriteLine("ERROR: ConnectionStrings__SchoolElectionsDB environment variable is not set.");
    return 1;
}

// SqlConnectionStringBuilder resolves the EFFECTIVE catalog exactly like SqlClient does (synonyms such as
// "Database" / "Initial Catalog", repeated keys), so this is the authoritative guard.
SqlConnectionStringBuilder csb;
try
{
    csb = new SqlConnectionStringBuilder(connStr);
}
catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
{
    Console.Error.WriteLine("REFUSING TO RUN: ConnectionStrings__SchoolElectionsDB is not a valid SQL Server connection string.");
    return 2;
}
if (string.IsNullOrWhiteSpace(csb.InitialCatalog) || !csb.InitialCatalog.EndsWith("_Test", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"REFUSING TO RUN: Database name '{csb.InitialCatalog}' does not end with '_Test'.");
    return 2;
}

// Used by the Playwright config at load time and again by the backend webServer command right before it starts the
// backend with this same environment: only check, never touch the database.
if (args.Contains("--validate-only"))
{
    var aliases = ConnectionStringAliases();
    if (aliases.Count > 0)
    {
        Console.Error.WriteLine("REFUSING TO RUN: these environment variables would also set ConnectionStrings:SchoolElectionsDB " +
                                $"in the backend: {string.Join(", ", aliases)}. Unset them.");
        return 2;
    }
    Console.WriteLine($"OK: the effective database '{csb.InitialCatalog}' ends with '_Test'.");
    return 0;
}

var reset = args.Contains("--reset");
var refreshDatesOnly = args.Contains("--refresh-dates");
var sueOpt = LoadSueOptions();

if (reset)
{
    Console.WriteLine($"Resetting test database {csb.InitialCatalog}...");
    var masterCsb = new SqlConnectionStringBuilder(connStr) { InitialCatalog = "master" };
    await using var masterConn = new SqlConnection(masterCsb.ConnectionString);
    await masterConn.OpenAsync();

    // Force-close active pooled connections (e.g. from a running local backend) before dropping the test DB.
    var safeDbName = csb.InitialCatalog.Replace("]", "]]");
    await using var dropCmd = masterConn.CreateCommand();
    dropCmd.CommandText = $"""
        IF DB_ID(@dbName) IS NOT NULL
        BEGIN
            ALTER DATABASE [{safeDbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{safeDbName}];
        END
        """;
    dropCmd.Parameters.AddWithValue("@dbName", csb.InitialCatalog);
    await dropCmd.ExecuteNonQueryAsync();
}

var options = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlServer(connStr)
    .Options;

await using var db = new AppDbContext(options);

if (refreshDatesOnly)
{
    await RefreshDateRelativeRecordsAsync(db, sueOpt);
    return 0;
}

var created = await db.Database.EnsureCreatedAsync();
Console.WriteLine(created
    ? $"Created schema for {csb.InitialCatalog}."
    : $"Database {csb.InitialCatalog} already exists.");

if (await db.Roles.AnyAsync())
{
    await RefreshDateRelativeRecordsAsync(db, sueOpt);
    Console.WriteLine($"Database already seeded; refreshed date-relative fixtures for {sueOpt.Today():yyyy-MM-dd}. Pass --reset to recreate and reseed.");
    return 0;
}

// 1. SUE Roles
db.Roles.AddRange(
    new Role { Id = 1, RoleName = "Student", OrderNo = 1, BusinessEntity = "SUE" },
    new Role { Id = 2, RoleName = "Teacher", OrderNo = 2, BusinessEntity = "SUE" },
    new Role { Id = 3, RoleName = "Admin", OrderNo = 3, BusinessEntity = "SUE" }
);

// 2. SUE Lookups (committees and phase statuses)
db.Statuses.AddRange(
    new Status { Id = 101, StatusName = "Leader", BusinessEntity = "SUE", OrderNo = 1550 },
    new Status { Id = 102, StatusName = "Co-Leader", BusinessEntity = "SUE", OrderNo = 1560 },
    new Status { Id = 103, StatusName = "Scientific Committee", BusinessEntity = "SUE", OrderNo = 1500 },
    new Status { Id = 104, StatusName = "Cultural Committee", BusinessEntity = "SUE", OrderNo = 1510 },
    new Status { Id = 105, StatusName = "Religious Committee", BusinessEntity = "SUE", OrderNo = 1520 },
    new Status { Id = 106, StatusName = "Sports Committee", BusinessEntity = "SUE", OrderNo = 1530 },
    new Status { Id = 107, StatusName = "Art Committee", BusinessEntity = "SUE", OrderNo = 1540 },
    new Status { Id = 201, StatusName = "Nomination", BusinessEntity = "SUE", OrderNo = 1570 },
    new Status { Id = 202, StatusName = "Voting", BusinessEntity = "SUE", OrderNo = 1580 },
    new Status { Id = 203, StatusName = "Closed", BusinessEntity = "SUE", OrderNo = 1590 },
    new Status { Id = 204, StatusName = "Announced", BusinessEntity = "SUE", OrderNo = 1600 }
);

// 3. Classes (4 election classes + 1 excluded graduate class)
db.TblClasses.AddRange(
    new TblClass { Id = 1, ClassName = "S1", GradeId = 1, StatusId = 1 },
    new TblClass { Id = 2, ClassName = "S2", GradeId = 1, StatusId = 1 },
    new TblClass { Id = 3, ClassName = "S3", GradeId = 2, StatusId = 1 },
    new TblClass { Id = 4, ClassName = "S4", GradeId = 2, StatusId = 1 },
    new TblClass { Id = 5, ClassName = "Class_Graduate_2026", GradeId = 3, StatusId = 1 }
);

// Fake test-only passwords hashed with BCrypt
var superHash = BCrypt.Net.BCrypt.HashPassword("SuperTest!123");
var teacherHash = BCrypt.Net.BCrypt.HashPassword("TeacherTest!123");
var studentHash = BCrypt.Net.BCrypt.HashPassword("StudentTest!123");

long loginId = 1;
long accountRoleId = 1;

void AddUser(long accId, string email, string fullName, long roleId, string passHash, string? nationalId = null, bool isActive = true)
{
    db.Accounts.Add(new Account
    {
        Id = accId,
        Email = email,
        FullNameEN = fullName,
        FullNameAR = fullName,
        NationalId = nationalId,
        PasswordHash = passHash,
        RoleId = roleId,
        IsActive = isActive,
        StatusId = 1
    });
    db.Logins.Add(new Login
    {
        Id = loginId++,
        AccountId = accId,
        Email = email,
        PasswordHash = passHash,
        StatusId = 1
    });
    db.AccountRoles.Add(new AccountRole
    {
        Id = accountRoleId++,
        AccountId = accId,
        RoleId = roleId,
        BusinessEntityName = "SUE"
    });
}

// 4. SuperAdmin
AddUser(7001, "superadmin@sue-test.local", "Union Admin Test", 3, superHash);

// 5. Whitelisted Class Teachers (token role "Admin")
var teachers = new (long id, string email, string name, long[] classes)[]
{
    (7836, "teacher.s1@sue-test.local", "Teacher S1", new long[] { 1 }),
    (7840, "teacher.s2@sue-test.local", "Teacher S2", new long[] { 2 }),
    (7841, "teacher.s3@sue-test.local", "Teacher S3", new long[] { 3 }),
    (7842, "teacher.s4@sue-test.local", "Teacher S4", new long[] { 4 }),
    (7843, "teacher.unassigned@sue-test.local", "Teacher Unassigned", Array.Empty<long>()),
    (7844, "teacher.multi@sue-test.local", "Teacher Multi", new long[] { 1, 2 })
};

foreach (var t in teachers)
{
    AddUser(t.id, t.email, t.name, 2, teacherHash);
    foreach (var cid in t.classes)
    {
        db.ReviewerSupervisorClassAssignments.Add(new ReviewerSupervisorClassAssignment
        {
            AccountId = t.id,
            ClassId = cid,
            StatusId = 1
        });
    }
}

// 6. Non-whitelisted Teacher (SUE Teacher role, not in AllowedTeacherIds)
AddUser(9001, "teacher.plain@sue-test.local", "Plain Teacher", 2, teacherHash);

// 7. Students across S1..S4 (14-digit Egyptian NationalId; 13th digit odd=Male, even=Female)
string MakeNationalId(int seq, bool male)
{
    var genderDigit = male ? "1" : "2";
    return $"30801010{seq:D4}{genderDigit}9";
}

int nidSeq = 1;
void AddStudent(long accId, long classId, string email, string name, bool male, bool isActive = true)
{
    AddUser(accId, email, name, 1, studentHash, MakeNationalId(nidSeq++, male), isActive);
    db.StudentExtensions.Add(new StudentExtension
    {
        AccountId = accId,
        ClassId = classId,
        StatusId = 1
    });
}

// S1: 5 boys, 5 girls, 1 absent boy, 1 inactive girl
for (int i = 1; i <= 5; i++)
    AddStudent(10100 + i, 1, $"s1.boy{i}@sue-test.local", $"S1 Boy {i}", true);
for (int i = 1; i <= 5; i++)
    AddStudent(10105 + i, 1, $"s1.girl{i}@sue-test.local", $"S1 Girl {i}", false);
AddStudent(10111, 1, "s1.absent@sue-test.local", "S1 Absent Student", true, true);
AddStudent(10112, 1, "s1.inactive@sue-test.local", "S1 Inactive Student", false, false);

// S2, S3, S4: 4 boys + 4 girls each
for (int c = 2; c <= 4; c++)
{
    long baseId = 10000 + c * 100;
    for (int i = 1; i <= 4; i++)
        AddStudent(baseId + i, c, $"s{c}.boy{i}@sue-test.local", $"S{c} Boy {i}", true);
    for (int i = 1; i <= 4; i++)
        AddStudent(baseId + 4 + i, c, $"s{c}.girl{i}@sue-test.local", $"S{c} Girl {i}", false);
}

// Excluded class student
AddStudent(10501, 5, "grad1@sue-test.local", "Graduate Student", true);

// 8. Today's absence record for s1.absent (matches app's SueOptions.Today())
await db.SaveChangesAsync();
await RefreshDateRelativeRecordsAsync(db, sueOpt);

// 9. Active election and initial Nomination phases for S1..S4
var election = new Election
{
    Name = "Student Union Election 2026 (Test)",
    IsActive = true,
    CreatedAt = DateTime.UtcNow,
    SchoolStage = "NotStarted",
    SchoolRound = 1,
    SchoolAnnounced = false
};
db.Elections.Add(election);
await db.SaveChangesAsync();

var committeeIds = new long[] { 101, 102, 103, 104, 105, 106, 107 };
for (long cid = 1; cid <= 4; cid++)
{
    foreach (var cmId in committeeIds)
    {
        db.Phases.Add(new Phase
        {
            ElectionId = election.Id,
            ClassId = cid,
            CommitteeId = cmId,
            StatusId = 201, // Nomination
            RoundNo = 1
        });
    }
}
await db.SaveChangesAsync();

Console.WriteLine($"Seeded {csb.InitialCatalog} successfully (Election Id={election.Id}).");
return 0;
