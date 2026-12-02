using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SchoolElections.Models;
using System.Collections.Concurrent;
using System.Data;

namespace SchoolElections.Services;

public interface IDbLockService
{
    // Acquires an exclusive lock tied to the current database transaction (SQL Server sp_getapplock),
    // falling back to an in-process keyed semaphore for non-SQL-Server test providers.
    Task<IAsyncDisposable?> AcquireTransactionLockAsync(string resource, int timeoutMs = 5000);
}

public class DbLockService : IDbLockService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InProcessLocks = new();
    private readonly AppDbContext _context;

    public DbLockService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IAsyncDisposable?> AcquireTransactionLockAsync(string resource, int timeoutMs = 5000)
    {
        if (_context.Database.IsSqlServer())
        {
            var currentTx = _context.Database.CurrentTransaction
                ?? throw new InvalidOperationException("AcquireTransactionLockAsync requires an active database transaction.");

            var conn = _context.Database.GetDbConnection();
            if (conn.State != ConnectionState.Open)
                await conn.OpenAsync();

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = currentTx.GetDbTransaction();
            cmd.CommandText =
                "EXEC @rc = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = @timeout;";

            var resParam = cmd.CreateParameter();
            resParam.ParameterName = "@res";
            resParam.DbType = DbType.String;
            resParam.Size = 255;
            resParam.Value = resource;
            cmd.Parameters.Add(resParam);

            var timeoutParam = cmd.CreateParameter();
            timeoutParam.ParameterName = "@timeout";
            timeoutParam.DbType = DbType.Int32;
            timeoutParam.Value = timeoutMs;
            cmd.Parameters.Add(timeoutParam);

            var rcParam = cmd.CreateParameter();
            rcParam.ParameterName = "@rc";
            rcParam.DbType = DbType.Int32;
            rcParam.Direction = ParameterDirection.Output;
            cmd.Parameters.Add(rcParam);

            await cmd.ExecuteNonQueryAsync();
            var rc = rcParam.Value is int code ? code : Convert.ToInt32(rcParam.Value);
            return rc >= 0 ? NoOpAsyncDisposable.Instance : null;
        }

        var sem = InProcessLocks.GetOrAdd(resource, _ => new SemaphoreSlim(1, 1));
        if (!await sem.WaitAsync(timeoutMs)) return null;
        return new SemaphoreReleaser(sem);
    }

    private sealed class NoOpAsyncDisposable : IAsyncDisposable
    {
        public static readonly NoOpAsyncDisposable Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SemaphoreReleaser : IAsyncDisposable
    {
        private readonly SemaphoreSlim _sem;
        public SemaphoreReleaser(SemaphoreSlim sem) => _sem = sem;
        public ValueTask DisposeAsync()
        {
            _sem.Release();
            return ValueTask.CompletedTask;
        }
    }
}
