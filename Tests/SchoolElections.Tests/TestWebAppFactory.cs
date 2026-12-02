using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SchoolElections.DTOs;
using SchoolElections.Models;
using SchoolElections.Services;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SchoolElections.Tests;

[CollectionDefinition("SueIntegration", DisableParallelization = true)]
public sealed class SueIntegrationCollection : ICollectionFixture<TestWebAppFactory>
{
}

public class TestWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DefaultTestJwtKey = "test-only-jwt-signing-key-for-xunit-integration-suite-64chars-ok";
    public const long AbsentStudentId = 10111;
    private const long AbsentStudentClassId = 1;
    private const long AbsentStudentLecturerId = 7836;

    private readonly string _environmentName;
    private readonly Dictionary<string, string?> _extraConfig;

    public string ConnectionString { get; }
    public string JwtKey { get; }

    public TestWebAppFactory() : this("Development", null) { }

    internal TestWebAppFactory(string environmentName, Dictionary<string, string?>? extraConfig = null)
    {
        _environmentName = environmentName;
        _extraConfig = extraConfig ?? new Dictionary<string, string?>();

        var connStr = Environment.GetEnvironmentVariable("ConnectionStrings__SchoolElectionsDB");
        if (string.IsNullOrWhiteSpace(connStr))
        {
            ConnectionString = string.Empty;
            JwtKey = DefaultTestJwtKey;
            return;
        }

        AssertTestDatabaseName(connStr);
        ConnectionString = connStr;

        var envJwt = Environment.GetEnvironmentVariable("Jwt__Key");
        JwtKey = !string.IsNullOrWhiteSpace(envJwt) && envJwt.Length >= 32
            ? envJwt
            : DefaultTestJwtKey;
    }

    public static void AssertTestDatabaseName(string connectionString)
    {
        var csb = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(csb.InitialCatalog) ||
            !csb.InitialCatalog.EndsWith("_Test", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"REFUSING TO RUN TESTS: Database '{csb.InitialCatalog}' does not end with '_Test'.");
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environmentName);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var overrides = new Dictionary<string, string?>
            {
                ["ConnectionStrings:SchoolElectionsDB"] = ConnectionString,
                ["Jwt:Key"] = JwtKey,
                ["RateLimiting:LoginPermitLimit"] = "10000",
                ["RateLimiting:LoginWindowSeconds"] = "60",
                ["RateLimiting:LoginMaxFailedAttempts"] = "5",
                ["RateLimiting:LoginLockoutMinutes"] = "15"
            };
            foreach (var kv in _extraConfig)
                overrides[kv.Key] = kv.Value;

            config.AddInMemoryCollection(overrides);
        });
    }

    public static HttpClient CreateAuthedClient(WebApplicationFactory<Program> factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<(HttpStatusCode Status, LoginResponseDto? Data, string RawBody)> LoginAsync(
        string email, string password, HttpClient? existingClient = null)
    {
        var client = existingClient ?? CreateClient();
        using var resp = await client.PostAsJsonAsync("/api/Auth/login", new { email, password });
        var raw = await resp.Content.ReadAsStringAsync();
        LoginResponseDto? data = null;
        if (resp.IsSuccessStatusCode)
        {
            data = JsonSerializer.Deserialize<LoginResponseDto>(raw, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
        }
        return (resp.StatusCode, data, raw);
    }

    public async Task<string> LoginTokenAsync(string email, string password)
    {
        var (status, data, raw) = await LoginAsync(email, password);
        Assert.True(status == HttpStatusCode.OK && data != null && !string.IsNullOrEmpty(data.Token),
            $"Expected 200 login for {email}, got {(int)status}: {raw}");
        return data!.Token;
    }

    Task IAsyncLifetime.InitializeAsync() => RefreshDateRelativeFixturesAsync();

    Task IAsyncLifetime.DisposeAsync() => base.DisposeAsync().AsTask();

    public async Task RefreshDateRelativeFixturesAsync()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
            return;

        AssertTestDatabaseName(ConnectionString);

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sueOpt = scope.ServiceProvider.GetRequiredService<IOptions<SueOptions>>().Value;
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

    public async Task ResetAndStartElectionAsync()
    {
        await RefreshDateRelativeFixturesAsync();
        var superToken = await LoginTokenAsync("superadmin@sue-test.local", "SuperTest!123");
        using var superClient = CreateAuthedClient(this, superToken);
        await superClient.PostAsync("/api/SuperAdmin/election/reset", null);
        using var startResp = await superClient.PostAsync("/api/SuperAdmin/election/start", null);
        Assert.Equal(HttpStatusCode.OK, startResp.StatusCode);
    }
}
