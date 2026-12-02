using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using Xunit;

namespace SchoolElections.Tests;

// Configuration supplied by the host (here: WebApplicationFactory overrides) must reach the JWT validation and the
// login rate limiter, and a missing signing key must still stop the app at startup.
public class ConfigurationTests
{
    private const string OverrideJwtKey = "override-jwt-key-only-for-configuration-tests-0123456789abcdef";

    [TestDbFact]
    public async Task HostOverrides_ForJwtKeyAndLoginRateLimit_AreHonored()
    {
        using var factory = new TestWebAppFactory("Development", new Dictionary<string, string?>
        {
            ["Jwt:Key"] = OverrideJwtKey,
            ["RateLimiting:LoginPermitLimit"] = "3",
            ["RateLimiting:LoginWindowSeconds"] = "60"
        });
        using var client = factory.CreateClient();

        var accounts = new[] { "s1.boy1", "s1.boy2", "s1.boy3" };
        var tokens = new List<string>();
        foreach (var a in accounts)
        {
            var (status, data, raw) = await factory.LoginAsync($"{a}@sue-test.local", "StudentTest!123", client);
            Assert.True(status == HttpStatusCode.OK, $"{a}: {(int)status} {raw}");
            tokens.Add(data!.Token);
        }

        // Tokens are signed with the overridden key ...
        new JwtSecurityTokenHandler().ValidateToken(tokens[0], new TokenValidationParameters
        {
            ValidIssuer = "SUE",
            ValidAudience = "SUEUsers",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(OverrideJwtKey))
        }, out _);

        // ... and the API validates them with that same key.
        using var authed = TestWebAppFactory.CreateAuthedClient(factory, tokens[0]);
        using var me = await authed.GetAsync("/api/Voting/status");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        // The 4th login from this client exceeds the overridden per-IP limit of 3 (all previous logins succeeded,
        // so this is the IP limiter, not the per-account failure throttle).
        var (fourth, _, body) = await factory.LoginAsync("s1.boy4@sue-test.local", "StudentTest!123", client);
        Assert.Equal(HttpStatusCode.TooManyRequests, fourth);
        Assert.Contains("Too many login attempts", body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short-key")]
    public void Startup_WithoutAValidJwtKey_FailsFastWithAClearMessage(string key)
    {
        using var factory = new TestWebAppFactory("Production", new Dictionary<string, string?> { ["Jwt:Key"] = key });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var messages = new List<string>();
        for (Exception? e = ex; e != null; e = e.InnerException) messages.Add(e.Message);
        if (ex is AggregateException agg) messages.AddRange(agg.Flatten().InnerExceptions.Select(e => e.Message));

        Assert.Contains(messages, m => m.Contains("Jwt:Key is missing or shorter than 32 bytes"));
    }

    [Theory]
    [InlineData("Jwt:Issuer", "")]
    [InlineData("Jwt:Issuer", "   ")]
    [InlineData("Jwt:Audience", "")]
    [InlineData("Jwt:Audience", "   ")]
    public void Startup_WithAnEmptyJwtIssuerOrAudience_FailsFastWithAClearMessage(string setting, string value)
    {
        using var factory = new TestWebAppFactory("Production", new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "a-valid-test-only-signing-key-of-at-least-32-bytes",
            [setting] = value
        });

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var messages = new List<string>();
        for (Exception? e = ex; e != null; e = e.InnerException) messages.Add(e.Message);
        if (ex is AggregateException agg) messages.AddRange(agg.Flatten().InnerExceptions.Select(e => e.Message));

        Assert.Contains(messages, m => m.Contains("Jwt:Issuer and Jwt:Audience must both be set"));
    }
}
