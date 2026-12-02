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
    private long? _cached;

    public ActiveElectionService(AppDbContext context)
    {
        _context = context;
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
            throw new InvalidOperationException("No active election found. Insert a row in SUE.Election with IsActive = 1.");

        return id.Value;
    }
}
