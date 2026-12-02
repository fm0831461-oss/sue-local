using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

[Collection("SueIntegration")]
public class AuthorizationTests
{
    private readonly TestWebAppFactory _factory;

    public AuthorizationTests(TestWebAppFactory factory)
    {
        _factory = factory;
    }

    [TestDbFact]
    public async Task RoleMatrix_ProtectedEndpoints_EnforceRoleBoundaries()
    {
        await _factory.ResetAndStartElectionAsync();

        var stuTok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        var teachTok = await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123");
        var superTok = await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");

        using var stu = TestWebAppFactory.CreateAuthedClient(_factory, stuTok);
        using var teach = TestWebAppFactory.CreateAuthedClient(_factory, teachTok);
        using var sup = TestWebAppFactory.CreateAuthedClient(_factory, superTok);

        // Student cannot access Admin, Analytics, SuperAdmin, or SchoolElection admin endpoints
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.GetAsync("/api/Admin/classes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.GetAsync("/api/Admin/analytics")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.GetAsync("/api/Admin/analytics/winners")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.GetAsync("/api/SuperAdmin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.PostAsync("/api/SuperAdmin/election/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.GetAsync("/api/SchoolElection/admin/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stu.PostAsync("/api/SchoolElection/admin/start-nomination", null)).StatusCode);

        // Teacher (Admin) cannot access SuperAdmin or SchoolElection admin write endpoints, or Student endpoints
        Assert.Equal(HttpStatusCode.Forbidden, (await teach.GetAsync("/api/SuperAdmin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teach.GetAsync("/api/SuperAdmin/students")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teach.PostAsync("/api/SuperAdmin/election/reset", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teach.PostAsync("/api/SchoolElection/admin/start-nomination", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teach.GetAsync("/api/Election/stage")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teach.GetAsync("/api/Voting/status")).StatusCode);

        // SuperAdmin cannot execute Teacher-only class mutations or Student endpoints
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.PostAsync("/api/Admin/classes/1/advance-to-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.PostAsync("/api/Admin/classes/1/close-voting", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.PostAsync("/api/Admin/classes/1/announce", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.GetAsync("/api/Election/stage")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sup.GetAsync("/api/Voting/ballot")).StatusCode);
    }

    [TestDbFact]
    public async Task CrossClassIsolation_TeacherS1_CannotAccessOrModifyClassS2()
    {
        await _factory.ResetAndStartElectionAsync();

        var teach1Tok = await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123");
        using var t1 = TestWebAppFactory.CreateAuthedClient(_factory, teach1Tok);

        Assert.Equal(HttpStatusCode.Forbidden, (await t1.GetAsync("/api/Admin/classes/2/results")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t1.GetAsync("/api/Admin/classes/2/students")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t1.GetAsync("/api/Admin/classes/2/non-voters")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t1.PostAsync("/api/Admin/classes/2/advance-to-voting?minutes=30", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t1.PostAsync("/api/Admin/classes/2/close-voting", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t1.PostAsync("/api/Admin/classes/2/announce", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await t1.PostAsJsonAsync("/api/Admin/classes/2/extend-timer", new { additionalMinutes = 10 })).StatusCode);

        // Own class succeeds
        Assert.Equal(HttpStatusCode.OK, (await t1.GetAsync("/api/Admin/classes/1/students")).StatusCode);
    }

    [TestDbFact]
    public async Task JwtValidation_TamperedUnsignedAndExpiredTokens_Return401()
    {
        var stuTok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        var parts = stuTok.Split('.');

        // 1. Tampered payload (escalate role to SuperAdmin without valid signature)
        var payloadJson = Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(parts[1]));
        var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(payloadJson)!;
        foreach (var k in dict.Keys.Where(k => k.Contains("role", StringComparison.OrdinalIgnoreCase)).ToList())
            dict[k] = "SuperAdmin";
        var tamperedPayload = Base64UrlEncoder.Encode(JsonSerializer.Serialize(dict));
        var tamperedJwt = $"{parts[0]}.{tamperedPayload}.{parts[2]}";

        // 2. Unsigned JWT (alg=none)
        var noneHeader = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var unsignedJwt = $"{noneHeader}.{tamperedPayload}.";

        // 3. Expired JWT signed with the real key
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_factory.JwtKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiredToken = new JwtSecurityToken(
            issuer: "SUE",
            audience: "SUEUsers",
            claims: new[] { new Claim(ClaimTypes.NameIdentifier, "7001"), new Claim(ClaimTypes.Role, "SuperAdmin") },
            notBefore: DateTime.UtcNow.AddHours(-2),
            expires: DateTime.UtcNow.AddHours(-1),
            signingCredentials: creds);
        var expiredJwt = new JwtSecurityTokenHandler().WriteToken(expiredToken);

        foreach (var badJwt in new[] { tamperedJwt, unsignedJwt, expiredJwt })
        {
            using var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", badJwt);
            using var resp = await client.GetAsync("/api/SuperAdmin/overview");
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }

    [TestDbFact]
    public async Task TimerValidation_InvalidMinutes_Returns400OnClassAndSchoolEndpoints()
    {
        await _factory.ResetAndStartElectionAsync();

        var t1Tok = await _factory.LoginTokenAsync("teacher.s1@sue-test.local", "TeacherTest!123");
        var supTok = await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");
        using var t1 = TestWebAppFactory.CreateAuthedClient(_factory, t1Tok);
        using var sup = TestWebAppFactory.CreateAuthedClient(_factory, supTok);

        foreach (var bad in new[] { -5, 0, 1441 })
        {
            using var r1 = await t1.PostAsync($"/api/Admin/classes/1/advance-to-voting?minutes={bad}", null);
            Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
            Assert.Contains("between 1 and 1440", await r1.Content.ReadAsStringAsync());

            using var r2 = await t1.PostAsync($"/api/Admin/classes/1/start-revote?minutes={bad}", null);
            Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);

            using var r3 = await t1.PostAsJsonAsync("/api/Admin/classes/1/extend-timer", new { additionalMinutes = bad });
            Assert.Equal(HttpStatusCode.BadRequest, r3.StatusCode);

            using var r4 = await sup.PostAsync($"/api/SchoolElection/admin/start-nomination?minutes={bad}", null);
            Assert.Equal(HttpStatusCode.BadRequest, r4.StatusCode);

            using var r5 = await sup.PostAsync($"/api/SchoolElection/admin/extend?minutes={bad}", null);
            Assert.Equal(HttpStatusCode.BadRequest, r5.StatusCode);
        }
    }

    [TestDbFact]
    public async Task NoActiveElection_ReturnsSanitized409WithoutSchemaDetails()
    {
        var supTok = await _factory.LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");
        var stuTok = await _factory.LoginTokenAsync("s1.boy1@sue-test.local", "StudentTest!123");
        using var sup = TestWebAppFactory.CreateAuthedClient(_factory, supTok);
        using var stu = TestWebAppFactory.CreateAuthedClient(_factory, stuTok);

        try
        {
            await sup.PostAsync("/api/SuperAdmin/election/reset", null);

            using var adminResp = await sup.GetAsync("/api/Admin/classes");
            var adminBody = await adminResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, adminResp.StatusCode);
            Assert.Contains("No active election is currently open.", adminBody);
            Assert.DoesNotContain("SUE.Election", adminBody);
            Assert.DoesNotContain("IsActive", adminBody);

            using var stuResp = await stu.GetAsync("/api/Election/stage");
            var stuBody = await stuResp.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, stuResp.StatusCode);
            Assert.DoesNotContain("SUE.Election", stuBody);
        }
        finally
        {
            await sup.PostAsync("/api/SuperAdmin/election/start", null);
        }
    }

    [TestDbFact]
    public async Task Swagger_DisabledInProductionAndEnabledInDevelopment()
    {
        using var devClient = _factory.CreateClient();
        using var devResp = await devClient.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, devResp.StatusCode);

        using var prodFactory = new TestWebAppFactory("Production");
        using var prodClient = prodFactory.CreateClient();
        using var prodResp = await prodClient.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.NotFound, prodResp.StatusCode);
    }
}
