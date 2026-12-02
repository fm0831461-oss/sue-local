using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace SchoolElections.Tests;

[Collection("SueIntegration")]
public class AuthTests
{
    private readonly TestWebAppFactory _factory;

    public AuthTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task Login_ValidAccounts_ReturnExpectedRoleAndToken()
    {
        var (supStatus, sup, _) = await _factory.LoginAsync("superadmin@sue-test.local", "SuperTest!123");
        Assert.Equal(HttpStatusCode.OK, supStatus);
        Assert.Equal("SuperAdmin", sup!.Role);
        Assert.False(string.IsNullOrEmpty(sup.Token));

        var (tStatus, teacher, _) = await _factory.LoginAsync("teacher.s1@sue-test.local", "TeacherTest!123");
        Assert.Equal(HttpStatusCode.OK, tStatus);
        Assert.Equal("Admin", teacher!.Role);
        Assert.Equal(1, teacher.ClassId);
        Assert.Equal("S1", teacher.ClassName);

        var (sStatus, stu, _) = await _factory.LoginAsync("s1.boy1@sue-test.local", "StudentTest!123");
        Assert.Equal(HttpStatusCode.OK, sStatus);
        Assert.Equal("Student", stu!.Role);
        Assert.Equal(1, stu.ClassId);
    }

    [TestDbFact]
    public async Task Login_WrongPassword_Returns401()
    {
        // Use a dedicated factory so failed attempts do not pollute shared cache state.
        using var isolated = new TestWebAppFactory();
        var (status, _, _) = await isolated.LoginAsync("s1.boy1@sue-test.local", "WrongPassword!");
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [TestDbFact]
    public async Task Login_EmptyWhitespaceOrOversizedInput_Returns400()
    {
        using var client = _factory.CreateClient();
        var huge = new string('a', 300);

        using var r1 = await client.PostAsJsonAsync("/api/Auth/login", new { email = "", password = "" });
        using var r2 = await client.PostAsJsonAsync("/api/Auth/login", new { email = "   ", password = "abc" });
        using var r3 = await client.PostAsJsonAsync("/api/Auth/login", new { email = $"{huge}@x.local", password = "abc" });
        using var r4 = await client.PostAsJsonAsync("/api/Auth/login", new { email = "s1.boy1@sue-test.local", password = huge });

        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, r3.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, r4.StatusCode);
    }

    [TestDbFact]
    public async Task Login_AbsentStudent_Returns403()
    {
        await _factory.RefreshDateRelativeFixturesAsync();
        var (status, _, body) = await _factory.LoginAsync("s1.absent@sue-test.local", "StudentTest!123");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains("absent", body, StringComparison.OrdinalIgnoreCase);
    }

    [TestDbFact]
    public async Task Login_InactiveStudent_Returns401()
    {
        using var isolated = new TestWebAppFactory();
        var (status, _, _) = await isolated.LoginAsync("s1.inactive@sue-test.local", "StudentTest!123");
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [TestDbFact]
    public async Task Login_NonWhitelistedTeacher_Returns401()
    {
        using var isolated = new TestWebAppFactory();
        var (status, _, _) = await isolated.LoginAsync("teacher.plain@sue-test.local", "TeacherTest!123");
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [TestDbFact]
    public async Task Login_UnassignedTeacher_Returns403()
    {
        var (status, _, body) = await _factory.LoginAsync("teacher.unassigned@sue-test.local", "TeacherTest!123");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains("not assigned", body, StringComparison.OrdinalIgnoreCase);
    }

    [TestDbFact]
    public async Task Login_MultiClassTeacher_Returns403()
    {
        var (status, _, body) = await _factory.LoginAsync("teacher.multi@sue-test.local", "TeacherTest!123");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains("multiple", body, StringComparison.OrdinalIgnoreCase);
    }

    [TestDbFact]
    public async Task Login_PerAccountThrottle_BlocksAfter5FailuresWithoutBlockingOtherAccounts()
    {
        using var isolated = new TestWebAppFactory("Development", new Dictionary<string, string?>
        {
            ["RateLimiting:LoginPermitLimit"] = "100",
            ["RateLimiting:LoginMaxFailedAttempts"] = "5",
            ["RateLimiting:LoginLockoutMinutes"] = "15"
        });
        using var client = isolated.CreateClient();

        for (int i = 0; i < 5; i++)
        {
            var (st, _, _) = await isolated.LoginAsync("s1.boy1@sue-test.local", "BadPass!", client);
            Assert.Equal(HttpStatusCode.Unauthorized, st);
        }

        var (sixthStatus, _, sixthBody) = await isolated.LoginAsync("s1.boy1@sue-test.local", "BadPass!", client);
        Assert.Equal(HttpStatusCode.TooManyRequests, sixthStatus);
        Assert.Contains("Too many login attempts", sixthBody);

        // Another account from the same IP is unaffected.
        var (otherStatus, _, _) = await isolated.LoginAsync("s1.boy2@sue-test.local", "StudentTest!123", client);
        Assert.Equal(HttpStatusCode.OK, otherStatus);

        // Successful login clears prior failed attempts.
        for (int i = 0; i < 3; i++)
        {
            var (st, _, _) = await isolated.LoginAsync("s1.boy3@sue-test.local", "BadPass!", client);
            Assert.Equal(HttpStatusCode.Unauthorized, st);
        }
        var (okStatus, _, _) = await isolated.LoginAsync("s1.boy3@sue-test.local", "StudentTest!123", client);
        Assert.Equal(HttpStatusCode.OK, okStatus);
        for (int i = 0; i < 3; i++)
        {
            var (st, _, _) = await isolated.LoginAsync("s1.boy3@sue-test.local", "BadPass!", client);
            Assert.Equal(HttpStatusCode.Unauthorized, st);
        }
    }

    [Fact]
    public void TestDbGuard_RefusesNonTestDatabaseName()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TestWebAppFactory.AssertTestDatabaseName("Server=localhost;Database=ElsewedySchoolSysDB_DEV;"));
        Assert.Contains("_Test", ex.Message);
    }
}
