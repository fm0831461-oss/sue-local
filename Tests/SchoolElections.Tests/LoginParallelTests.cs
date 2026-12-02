using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SchoolElections.Models;
using SchoolElections.Services;
using System.Net;
using Xunit;

namespace SchoolElections.Tests;

// Counts (and slows down) password checks, so parallel logins really overlap inside the check.
public sealed class CountingStudentService : IStudentService
{
    public sealed class Counter
    {
        public int Authentications;
    }

    private readonly IStudentService _inner;
    private readonly Counter _counter;

    public CountingStudentService(IStudentService inner, Counter counter)
    {
        _inner = inner;
        _counter = counter;
    }

    public async Task<AppUser?> AuthenticateAsync(string email, string password)
    {
        Interlocked.Increment(ref _counter.Authentications);
        await Task.Delay(500);
        return await _inner.AuthenticateAsync(email, password);
    }

    public Task<bool> IsBlockedAsync(long studentId) => _inner.IsBlockedAsync(studentId);
    public Task<HashSet<long>> AbsentTodayIdsAsync() => _inner.AbsentTodayIdsAsync();
    public Task<List<StudentInfo>> AllStudentsOfClassAsync(long classId) => _inner.AllStudentsOfClassAsync(classId);
    public Task<List<StudentInfo>> EligibleStudentsOfClassAsync(long classId) => _inner.EligibleStudentsOfClassAsync(classId);
    public Task<Dictionary<long, List<StudentInfo>>> EligibleStudentsByClassAsync(IEnumerable<long> classIds) => _inner.EligibleStudentsByClassAsync(classIds);
    public Task<StudentInfo?> FindStudentAsync(long studentId) => _inner.FindStudentAsync(studentId);
    public Task<List<TblClass>> ElectionClassesAsync() => _inner.ElectionClassesAsync();
    public Task<List<TeacherInfo>> TeachersAsync() => _inner.TeachersAsync();
    public IQueryable<long> StudentAccountIdsQuery(long studentRoleId) => _inner.StudentAccountIdsQuery(studentRoleId);
    public IQueryable<long> TeacherAccountIdsQuery(long teacherRoleId) => _inner.TeacherAccountIdsQuery(teacherRoleId);
    public string? GenderOf(string? nationalId) => _inner.GenderOf(nationalId);
}

[Collection("SueIntegration")]
public class LoginParallelTests
{
    private readonly TestWebAppFactory _factory;

    public LoginParallelTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task ParallelWrongPasswords_RunAtMostTheLimitOfPasswordChecks()
    {
        const int maxFailedAttempts = 5;   // the fixture's RateLimiting:LoginMaxFailedAttempts
        const int parallel = 20;
        var counter = new CountingStudentService.Counter();

        // Own host: its own (empty) in-memory login throttle, and the counting password check.
        await using var host = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddScoped<StudentService>();
            services.AddScoped<IStudentService>(sp => new CountingStudentService(sp.GetRequiredService<StudentService>(), counter));
        }));

        using var client = host.CreateClient();
        var results = await Task.WhenAll(Enumerable.Range(0, parallel).Select(async _ =>
            (await _factory.LoginAsync("s1.boy1@sue-test.local", "WrongPassword!1", client)).Status));

        Assert.True(counter.Authentications <= maxFailedAttempts,
            $"{counter.Authentications} password checks ran for {parallel} parallel wrong-password logins (limit {maxFailedAttempts})");
        Assert.Equal(maxFailedAttempts, results.Count(s => s == HttpStatusCode.Unauthorized));
        Assert.Equal(parallel - maxFailedAttempts, results.Count(s => s == HttpStatusCode.TooManyRequests));

        // Locked out now, even with the right password, and without running the check.
        var locked = await _factory.LoginAsync("s1.boy1@sue-test.local", "StudentTest!123", client);
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.Status);
        Assert.Equal(maxFailedAttempts, counter.Authentications);
    }
}
