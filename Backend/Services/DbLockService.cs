using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SchoolElections.Models;
using System.Collections.Concurrent;
using System.Data;

namespace SchoolElections.Services;

public enum DbLockMode
{
    Exclusive,
    Shared
}

public interface IDbLockService
{
    // Acquires a lock tied to the current database transaction (SQL Server sp_getapplock), held until commit/rollback.
    // Shared locks are compatible with each other and block (and are blocked by) Exclusive locks on the same resource.
    // Falls back to an in-process keyed semaphore for non-SQL-Server test providers (where Shared behaves as Exclusive).
    // Throws ElectionBusyException when the lock could not be acquired within timeoutMs (or SQL Server chose this
    // request as a deadlock victim), which the API turns into a retryable 503.
    Task<IAsyncDisposable> AcquireTransactionLockAsync(string resource, int timeoutMs = 5000, DbLockMode mode = DbLockMode.Exclusive);
}

public class DbLockService : IDbLockService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InProcessLocks = new();
    private readonly AppDbContext _context;

    public DbLockService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IAsyncDisposable> AcquireTransactionLockAsync(string resource, int timeoutMs = 5000, DbLockMode mode = DbLockMode.Exclusive)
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
                "EXEC @rc = sp_getapplock @Resource = @res, @LockMode = @mode, @LockOwner = 'Transaction', @LockTimeout = @timeout;";

            var resParam = cmd.CreateParameter();
            resParam.ParameterName = "@res";
            resParam.DbType = DbType.String;
            resParam.Size = 255;
            resParam.Value = resource;
            cmd.Parameters.Add(resParam);

            var modeParam = cmd.CreateParameter();
            modeParam.ParameterName = "@mode";
            modeParam.DbType = DbType.String;
            modeParam.Size = 32;
            modeParam.Value = mode == DbLockMode.Shared ? "Shared" : "Exclusive";
            cmd.Parameters.Add(modeParam);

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
            if (rc < 0) throw new ElectionBusyException(resource);
            return NoOpAsyncDisposable.Instance;
        }

        var sem = InProcessLocks.GetOrAdd(resource, _ => new SemaphoreSlim(1, 1));
        if (!await sem.WaitAsync(timeoutMs)) throw new ElectionBusyException(resource);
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
