using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SchoolElections.Models;
using System.Security.Cryptography;
using System.Text;

namespace SchoolElections.Services;

public sealed class StudentInfo
{
    public long Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? NationalId { get; set; }
    public long ClassId { get; set; }
    public bool AccountActive { get; set; }
}

public sealed class TeacherInfo
{
    public long Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public long? ClassId { get; set; }
    public string? ClassName { get; set; }
}

public interface IStudentService
{
    Task<AppUser?> AuthenticateAsync(string email, string password);
    Task<bool> IsBlockedAsync(long studentId);
    Task<HashSet<long>> AbsentTodayIdsAsync();
    Task<List<StudentInfo>> AllStudentsOfClassAsync(long classId);
    Task<List<StudentInfo>> EligibleStudentsOfClassAsync(long classId);
    Task<Dictionary<long, List<StudentInfo>>> EligibleStudentsByClassAsync(IEnumerable<long> classIds);
    Task<StudentInfo?> FindStudentAsync(long studentId);
    Task<(bool success, string message)> BlockAsync(long classId, long studentId, long adminId);
    Task<(bool success, string message)> UnblockAsync(long classId, long studentId, long adminId);
    Task<List<TblClass>> ElectionClassesAsync();
    Task<List<TeacherInfo>> TeachersAsync();
    IQueryable<long> StudentAccountIdsQuery(long studentRoleId);
    IQueryable<long> TeacherAccountIdsQuery(long teacherRoleId);
    string? GenderOf(string? nationalId);
}

public class StudentService : IStudentService
{
    private readonly AppDbContext _context;
    private readonly ILookupService _lookups;
    private readonly SueOptions _opt;
    private HashSet<long>? _absent;

    public StudentService(AppDbContext context, ILookupService lookups, IOptions<SueOptions> options)
    {
        _context = context;
        _lookups = lookups;
        _opt = options.Value;
    }

    // ------------------------------------------------------------------ login

    public async Task<AppUser?> AuthenticateAsync(string email, string password)
    {
        var normalizedEmail = (email ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrEmpty(password)) return null;

        // Login table is used ONLY for authentication. Never use Account.Email for login.
        var login = await _context.Logins.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Email == normalizedEmail && l.StatusId == 1);
        if (login == null || login.PasswordHash == null || login.AccountId == null) return null;

        bool ok;
        try
        {
            ok = login.PasswordHash.StartsWith("$2")
                ? BCrypt.Net.BCrypt.Verify(password, login.PasswordHash)
                : ConstantTimeEquals(password, login.PasswordHash);
        }
        catch
        {
            ok = false;
        }
        if (!ok) return null;

        // Account table is used ONLY to fetch user profile data, never for authentication.
        var account = await _context.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == login.AccountId && a.IsActive == true);
        if (account == null) return null;

        var roles = await _lookups.GetRolesAsync();
        var sueBe = _opt.Roles.BusinessEntity.Trim();
        var accountRoles = await _context.AccountRoles.AsNoTracking()
            .Where(ar => ar.AccountId == account.Id)
            .ToListAsync();

        bool HasRole(long roleId, params string[] allowedEntities) =>
            accountRoles.Any(ar =>
                ar.RoleId == roleId &&
                allowedEntities.Any(be => string.Equals((ar.BusinessEntityName ?? string.Empty).Trim(), be, StringComparison.OrdinalIgnoreCase)));

        string role;
        if (HasRole(roles.AdminId, sueBe, "General"))
        {
            role = "SuperAdmin"; // union admins (shown as "Admin" in the UI)
        }
        else if (HasRole(roles.TeacherId, sueBe) && _opt.AllowedTeacherIds.Contains(account.Id))
        {
            // Only whitelisted teachers with RoleId=99 & BusinessEntity='SUE' (ignore 'General' and engineers).
            role = "Admin";
        }
        else if (HasRole(roles.StudentId, sueBe, "100"))
        {
            role = "Student";
        }
        else
        {
            return null;
        }

        long? classId = null;
        string? className = null;
        bool hasMultipleClasses = false;

        if (role == "Student")
        {
            classId = await (
                from s in _context.StudentExtensions.AsNoTracking()
                join c in _context.TblClasses.AsNoTracking() on s.ClassId equals c.Id
                where s.AccountId == account.Id && c.StatusId == 1
                select (long?)c.Id
            ).FirstOrDefaultAsync();
            if (classId == null) return null;
        }
        else if (role == "Admin")
        {
            var assignedClassIds = await _context.ReviewerSupervisorClassAssignments.AsNoTracking()
                .Where(r => r.AccountId == account.Id && r.StatusId == 1)
                .Select(r => r.ClassId)
                .Distinct()
                .ToListAsync();

            if (assignedClassIds.Count > 1)
            {
                hasMultipleClasses = true;
            }
            else if (assignedClassIds.Count == 1)
            {
                var cls = await _context.TblClasses.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == assignedClassIds[0] && c.StatusId == 1);
                classId = cls?.Id;
                className = cls?.ClassName;
            }
        }

        return new AppUser
        {
            UserId = account.Id,
            Username = login.Email ?? string.Empty,
            FullName = account.FullNameEN ?? account.FullNameAR ?? string.Empty,
            Role = role,
            ClassId = classId,
            ClassName = className,
            HasMultipleClasses = hasMultipleClasses
        };
    }

    // Constant-time comparison for legacy non-BCrypt passwords without leaking length via timing.
    private static bool ConstantTimeEquals(string provided, string stored)
    {
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(stored));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    // ------------------------------------------------------------------ absence = blocked

    public async Task<HashSet<long>> AbsentTodayIdsAsync()
    {
        if (_absent != null) return _absent;
        var today = _opt.Today();
        var ids = await _context.AbsenceRecords.AsNoTracking()
            .Where(a => a.DateOfAbsence == today)
            .Select(a => a.StudentId)
            .Distinct()
            .ToListAsync();
        _absent = ids.ToHashSet();
        return _absent;
    }

    public async Task<bool> IsBlockedAsync(long studentId)
        => (await AbsentTodayIdsAsync()).Contains(studentId);

    public async Task<(bool success, string message)> BlockAsync(long classId, long studentId, long adminId)
    {
        var student = await FindStudentAsync(studentId);
        if (student == null || student.ClassId != classId)
            return (false, "Student not found in this class.");

        if (await IsBlockedAsync(studentId))
            return (false, "This student is already marked absent today.");

        _context.AbsenceRecords.Add(new AbsenceRecord
        {
            StudentId = studentId,
            ClassId = classId,
            DateOfAbsence = _opt.Today(),
            LecturerId = adminId,
            SessionId = _opt.Absence.SessionId,
            AbsenceTypeId = _opt.Absence.AbsenceTypeId
        });
        await _context.SaveChangesAsync();
        _absent = null;
        return (true, "Student marked absent, so they cannot take part today.");
    }

    public async Task<(bool success, string message)> UnblockAsync(long classId, long studentId, long adminId)
    {
        var today = _opt.Today();
        // Only remove the records this app wrote (same session + absence type), never real attendance data.
        var rows = await _context.AbsenceRecords
            .Where(a => a.StudentId == studentId && a.DateOfAbsence == today
                        && a.SessionId == _opt.Absence.SessionId
                        && a.AbsenceTypeId == _opt.Absence.AbsenceTypeId)
            .ToListAsync();

        if (rows.Count == 0)
        {
            return (false, await IsBlockedAsync(studentId)
                ? "This absence was recorded by the attendance system, so it can only be removed there."
                : "This student is not marked absent.");
        }

        _context.AbsenceRecords.RemoveRange(rows);
        await _context.SaveChangesAsync();
        _absent = null;
        return (true, "Student is no longer marked absent.");
    }

    // ------------------------------------------------------------------ role queries

    public IQueryable<long> StudentAccountIdsQuery(long studentRoleId)
    {
        var sueBe = _opt.Roles.BusinessEntity.Trim();
        return _context.AccountRoles.AsNoTracking()
            .Where(ar => ar.AccountId != null && ar.RoleId == studentRoleId &&
                (ar.BusinessEntityName == sueBe || ar.BusinessEntityName == "100"))
            .Select(ar => ar.AccountId!.Value)
            .Distinct();
    }

    public IQueryable<long> TeacherAccountIdsQuery(long teacherRoleId)
    {
        var sueBe = _opt.Roles.BusinessEntity.Trim();
        var allowed = _opt.AllowedTeacherIds;
        return _context.AccountRoles.AsNoTracking()
            .Where(ar => ar.AccountId != null && ar.RoleId == teacherRoleId &&
                ar.BusinessEntityName == sueBe &&
                allowed.Contains(ar.AccountId.Value))
            .Select(ar => ar.AccountId!.Value)
            .Distinct();
    }

    // ------------------------------------------------------------------ students

    private async Task<IQueryable<StudentInfo>> StudentQueryAsync()
    {
        var studentRole = (await _lookups.GetRolesAsync()).StudentId;
        var studentIds = StudentAccountIdsQuery(studentRole);
        return
            from a in _context.Accounts.AsNoTracking()
            join se in _context.StudentExtensions.AsNoTracking() on a.Id equals se.AccountId
            join c in _context.TblClasses.AsNoTracking() on se.ClassId equals c.Id
            join l in _context.Logins.AsNoTracking() on a.Id equals l.AccountId into logins
            from l in logins.DefaultIfEmpty()
            where studentIds.Contains(a.Id) && c.StatusId == 1
            select new StudentInfo
            {
                Id = a.Id,
                FullName = a.FullNameEN ?? a.FullNameAR ?? "",
                Email = l != null ? (l.Email ?? "") : "",
                NationalId = a.NationalId,
                ClassId = se.ClassId!.Value,
                AccountActive = a.IsActive == true
            };
    }

    public async Task<StudentInfo?> FindStudentAsync(long studentId)
        => await (await StudentQueryAsync()).FirstOrDefaultAsync(s => s.Id == studentId);

    public async Task<List<StudentInfo>> AllStudentsOfClassAsync(long classId)
        => await (await StudentQueryAsync()).Where(s => s.ClassId == classId).OrderBy(s => s.FullName).ToListAsync();

    // Students who can take part: active account and not absent today.
    public async Task<List<StudentInfo>> EligibleStudentsOfClassAsync(long classId)
    {
        var absent = await AbsentTodayIdsAsync();
        var all = await AllStudentsOfClassAsync(classId);
        return all.Where(s => s.AccountActive && !absent.Contains(s.Id)).ToList();
    }

    // Batch version of EligibleStudentsOfClassAsync across multiple classes (one student query + one absence lookup).
    public async Task<Dictionary<long, List<StudentInfo>>> EligibleStudentsByClassAsync(IEnumerable<long> classIds)
    {
        var ids = classIds.Distinct().ToList();
        var result = ids.ToDictionary(id => id, _ => new List<StudentInfo>());
        if (ids.Count == 0) return result;

        var absent = await AbsentTodayIdsAsync();
        var rows = await (await StudentQueryAsync())
            .Where(s => ids.Contains(s.ClassId) && s.AccountActive)
            .OrderBy(s => s.FullName)
            .ToListAsync();

        foreach (var s in rows)
        {
            if (absent.Contains(s.Id)) continue;
            result[s.ClassId].Add(s);
        }
        return result;
    }

    // Classes that really have students (graduates / trainees are left out).
    public async Task<List<TblClass>> ElectionClassesAsync()
    {
        var excluded = _opt.ExcludedClasses;
        var studentRole = (await _lookups.GetRolesAsync()).StudentId;
        var studentIds = StudentAccountIdsQuery(studentRole);

        var classIdsWithStudents = await (
            from a in _context.Accounts.AsNoTracking()
            join se in _context.StudentExtensions.AsNoTracking() on a.Id equals se.AccountId
            where studentIds.Contains(a.Id) && se.ClassId != null
            select se.ClassId!.Value).Distinct().ToListAsync();

        var classes = await _context.TblClasses.AsNoTracking()
            .Where(c => c.StatusId == 1 && classIdsWithStudents.Contains(c.Id))
            .OrderBy(c => c.Id)
            .ToListAsync();

        return classes.Where(c => c.ClassName == null || !excluded.Contains(c.ClassName)).ToList();
    }

    // ------------------------------------------------------------------ teachers (from ReviewerSupervisorClassAssignment)

    public async Task<List<TeacherInfo>> TeachersAsync()
    {
        var teacherRole = (await _lookups.GetRolesAsync()).TeacherId;
        var teacherIds = TeacherAccountIdsQuery(teacherRole);

        var rows = await (
            from a in _context.Accounts.AsNoTracking()
            join l in _context.Logins.AsNoTracking() on a.Id equals l.AccountId into logins
            from l in logins.DefaultIfEmpty()
            where teacherIds.Contains(a.Id)
            orderby a.FullNameEN
            select new { a.Id, a.FullNameEN, a.FullNameAR, LoginEmail = l != null ? l.Email : null, a.IsActive }
        ).ToListAsync();

        var assignments = await _context.ReviewerSupervisorClassAssignments.AsNoTracking()
            .Where(r => _opt.AllowedTeacherIds.Contains(r.AccountId) && r.StatusId == 1)
            .ToListAsync();
        var classes = await _context.TblClasses.AsNoTracking()
            .Where(c => c.StatusId == 1)
            .ToDictionaryAsync(c => c.Id);

        var result = new List<TeacherInfo>();
        foreach (var r in rows)
        {
            var teacherClasses = assignments.Where(a => a.AccountId == r.Id).Select(a => a.ClassId).Distinct().ToList();
            TblClass? cls = teacherClasses.Count == 1 && classes.TryGetValue(teacherClasses[0], out var found) ? found : null;
            result.Add(new TeacherInfo
            {
                Id = r.Id,
                FullName = r.FullNameEN ?? r.FullNameAR ?? "",
                Email = r.LoginEmail ?? "",
                IsActive = r.IsActive == true,
                ClassId = cls?.Id,
                ClassName = cls?.ClassName
            });
        }
        return result;
    }

    // ------------------------------------------------------------------ gender (no table needed)

    // Egyptian national id: the 13th digit is odd for males and even for females.
    public string? GenderOf(string? nationalId)
    {
        if (string.IsNullOrWhiteSpace(nationalId)) return null;
        var id = nationalId.Trim();
        if (id.Length != 14 || !id.All(char.IsDigit)) return null;
        return (id[12] - '0') % 2 == 1 ? "Male" : "Female";
    }
}
