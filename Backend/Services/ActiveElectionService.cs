using Microsoft.EntityFrameworkCore;
using SchoolElections.Models;

namespace SchoolElections.Services;

public interface IActiveElectionService
{
    Task<long> GetActiveElectionIdAsync();
    Task<long?> GetActiveElectionIdOrNullAsync();
    void InvalidateCache();
}

public class ActiveElectionService : IActiveElectionService
{
    private readonly AppDbContext _context;
    private readonly ILogger<ActiveElectionService> _logger;
    private long? _cached;

    public ActiveElectionService(AppDbContext context, ILogger<ActiveElectionService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public void InvalidateCache() => _cached = null;

    public async Task<long?> GetActiveElectionIdOrNullAsync()
    {
        if (_cached.HasValue) return _cached.Value;

        var id = await _context.Elections.AsNoTracking()
            .Where(e => e.IsActive == true)
            .OrderByDescending(e => e.Id)
            .Select(e => (long?)e.Id)
            .FirstOrDefaultAsync();

        _cached = id;
        return id;
    }

    public async Task<long> GetActiveElectionIdAsync()
    {
        var id = await GetActiveElectionIdOrNullAsync();
        if (id == null)
        {
            _logger.LogWarning("No active election found in SUE.Election (IsActive = 1).");
            throw new NoActiveElectionException("No active election is currently open.");
        }

        return id.Value;
    }
}
