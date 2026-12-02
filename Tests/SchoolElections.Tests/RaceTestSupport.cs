using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SchoolElections.Models;
using SchoolElections.Services;
using System.Data.Common;

namespace SchoolElections.Tests;

// Holds the next INSERT into the given SUE table open for a fixed time (inside the submitting transaction), so a
// test can deterministically run an admin action while a vote / nomination is "in flight" between its checks and
// its commit.
public class InsertDelayInterceptor : DbCommandInterceptor
{
    private readonly string _table;
    private int _armed;
    private TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public InsertDelayInterceptor(string table)
    {
        _table = $"[SUE].[{table}]";
    }

    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(1500);

    // Completes when an armed INSERT has been reached (and is now being held).
    public Task Reached => _reached.Task;

    public void Arm()
    {
        _reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _armed, 1);
    }

    private bool IsTargetInsert(DbCommand command) =>
        command.CommandText.Contains(_table, StringComparison.OrdinalIgnoreCase) &&
        (command.CommandText.Contains("INSERT", StringComparison.OrdinalIgnoreCase) ||
         command.CommandText.Contains("MERGE", StringComparison.OrdinalIgnoreCase));

    private async Task HoldIfArmedAsync(DbCommand command, CancellationToken ct)
    {
        if (!IsTargetInsert(command) || Interlocked.CompareExchange(ref _armed, 0, 1) != 1) return;
        _reached.TrySetResult();
        await Task.Delay(Delay, ct);
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await HoldIfArmedAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await HoldIfArmedAsync(command, cancellationToken);
        return result;
    }
}

public sealed class VoteInsertDelayInterceptor : InsertDelayInterceptor
{
    public VoteInsertDelayInterceptor() : base("Vote") { }
}

public sealed class CandidateInsertDelayInterceptor : InsertDelayInterceptor
{
    public CandidateInsertDelayInterceptor() : base("Candidate") { }
}

public static class RaceTestFactory
{
    // Logs in through the race factory itself (its own login rate limiter), so race tests don't eat into the
    // shared fixture's per-IP login budget, and reuses one token per account.
    public static async Task<HttpClient> ClientAsAsync(
        WebApplicationFactory<Program> race, TestWebAppFactory baseFactory, Dictionary<string, string> tokens,
        string email, string password)
    {
        if (!tokens.TryGetValue(email, out var token))
        {
            using var loginClient = race.CreateClient();
            var (status, data, raw) = await baseFactory.LoginAsync(email, password, loginClient);
            if (status != System.Net.HttpStatusCode.OK || data == null || string.IsNullOrEmpty(data.Token))
                throw new InvalidOperationException($"Expected 200 login for {email}, got {(int)status}: {raw}");
            token = data.Token;
            tokens[email] = token;
        }
        return TestWebAppFactory.CreateAuthedClient(race, token);
    }

    // A factory on the same _Test database whose DbContext carries the given interceptor and which does not run the
    // PhaseTimerBackgroundService (so the timer can't close phases behind the test's back).
    public static WebApplicationFactory<Program> Create(TestWebAppFactory baseFactory, DbCommandInterceptor? interceptor = null)
    {
        return baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                                                  d.ImplementationType == typeof(PhaseTimerBackgroundService)).ToList())
                services.Remove(d);

            if (interceptor == null) return;
            foreach (var d in services.Where(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>) ||
                                                  d.ServiceType == typeof(DbContextOptions)).ToList())
                services.Remove(d);
            services.AddDbContext<AppDbContext>(o => o
                .UseSqlServer(baseFactory.ConnectionString)
                .AddInterceptors(interceptor));
        }));
    }
}

// Holds a SQL Server application lock from a separate connection (as another request would), so a test can make
// the app wait for that lock. Dispose (or CommitAsync) releases it.
public sealed class ExternalAppLock : IAsyncDisposable
{
    private readonly Microsoft.Data.SqlClient.SqlConnection _conn;
    private readonly Microsoft.Data.SqlClient.SqlTransaction _tx;

    private ExternalAppLock(Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction tx)
    {
        _conn = conn;
        _tx = tx;
    }

    public Microsoft.Data.SqlClient.SqlConnection Connection => _conn;
    public Microsoft.Data.SqlClient.SqlTransaction Transaction => _tx;

    public static async Task<ExternalAppLock> AcquireAsync(string connectionString, string resource)
    {
        TestWebAppFactory.AssertTestDatabaseName(connectionString);
        var conn = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await conn.OpenAsync();
        var tx = (Microsoft.Data.SqlClient.SqlTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DECLARE @rc int; EXEC @rc = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000; SELECT @rc;";
        cmd.Parameters.AddWithValue("@res", resource);
        var rc = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        if (rc < 0) throw new InvalidOperationException($"Could not take test lock {resource}: {rc}");
        return new ExternalAppLock(conn, tx);
    }

    public Task CommitAsync() => _tx.CommitAsync();

    public async ValueTask DisposeAsync()
    {
        try { await _tx.DisposeAsync(); } finally { await _conn.DisposeAsync(); }
    }
}
