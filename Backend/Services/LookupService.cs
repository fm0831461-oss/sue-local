using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using SchoolElections.Models;

namespace SchoolElections.Services;

// The committees and the phase statuses are both rows of dbo.Status.
// Static reference rows (dbo.Status and dbo.Roles) are cached in IMemoryCache with a short absolute TTL.
public sealed class SueLookups
{
    public Status Secretary { get; init; } = null!;
    public Status Assistant { get; init; } = null!;
    public List<Status> Others { get; init; } = new();

    public long NominationId { get; init; }
    public long VotingId { get; init; }
    public long ClosedId { get; init; }
    public long AnnouncedId { get; init; }

    public List<Status> AllCommittees => new List<Status> { Secretary, Assistant }.Concat(Others).ToList();
    public HashSet<long> OtherIds => Others.Select(o => o.Id).ToHashSet();

    public string CommitteeName(long? id) =>
        AllCommittees.FirstOrDefault(c => c.Id == id)?.StatusName ?? "?";

    public string PhaseName(long? statusId)
    {
        if (statusId == NominationId) return "Nomination";
        if (statusId == VotingId) return "Voting";
        if (statusId == ClosedId) return "Closed";
        if (statusId == AnnouncedId) return "Announced";
        return "Nomination";
    }
}

public sealed record SueRoles(long StudentId, long TeacherId, long AdminId);

public interface ILookupService
{
    Task<SueLookups> GetAsync();
    Task<SueRoles> GetRolesAsync();
}

public class LookupService : ILookupService
{
    private const string StatusCacheKey = "sue:lookups:statuses";
    private const string RolesCacheKey = "sue:lookups:roles";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _context;
    private readonly SueOptions _opt;
    private readonly IMemoryCache _cache;
    private readonly ILogger<LookupService> _logger;

    public LookupService(AppDbContext context, IOptions<SueOptions> options, IMemoryCache cache, ILogger<LookupService> logger)
    {
        _context = context;
        _opt = options.Value;
        _cache = cache;
        _logger = logger;
    }

    public async Task<SueLookups> GetAsync()
    {
        if (_cache.TryGetValue(StatusCacheKey, out SueLookups? cached) && cached != null)
            return cached;

        var all = await _context.Statuses.AsNoTracking().ToListAsync();

        Status Find(string name, string what)
        {
            // rows that belong to SUE win over a same-named row of another project
            var hit = all
                .Where(s => string.Equals((s.StatusName ?? "").Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => string.Equals((s.BusinessEntity ?? "").Trim(), _opt.Roles.BusinessEntity.Trim(), StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(s => s.Id)
                .FirstOrDefault();
            if (hit == null)
            {
                _logger.LogError(
                    "{LookupType} '{LookupName}' was not found in dbo.Status. Run Backend/Scripts/seed_sue_lookups.sql or fix the Sue section in appsettings.json.",
                    what, name);
                throw new SueConfigException("Election configuration is incomplete. Please contact an administrator.");
            }
            return hit;
        }

        var others = new List<Status>();
        foreach (var name in _opt.CommitteeNames.Others)
            others.Add(Find(name, "Committee"));

        var result = new SueLookups
        {
            Secretary = Find(_opt.CommitteeNames.Secretary, "Committee"),
            Assistant = Find(_opt.CommitteeNames.AssistantSecretary, "Committee"),
            Others = others,
            NominationId = Find(_opt.StatusNames.Nomination, "Status").Id,
            VotingId = Find(_opt.StatusNames.Voting, "Status").Id,
            ClosedId = Find(_opt.StatusNames.Closed, "Status").Id,
            AnnouncedId = Find(_opt.StatusNames.Announced, "Status").Id
        };
        _cache.Set(StatusCacheKey, result, CacheTtl);
        return result;
    }

    public async Task<SueRoles> GetRolesAsync()
    {
        if (_cache.TryGetValue(RolesCacheKey, out SueRoles? cached) && cached != null)
            return cached;

        var be = _opt.Roles.BusinessEntity.Trim();
        var rows = (await _context.Roles.AsNoTracking().ToListAsync())
            .Where(r => string.Equals((r.BusinessEntity ?? "").Trim(), be, StringComparison.OrdinalIgnoreCase))
            .ToList();

        long Find(string name)
        {
            var hit = rows.FirstOrDefault(r =>
                string.Equals((r.RoleName ?? "").Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit == null)
            {
                _logger.LogError(
                    "Role '{RoleName}' with BusinessEntity '{BusinessEntity}' was not found in dbo.Roles. Fix the Sue:Roles section in appsettings.json.",
                    name, be);
                throw new SueConfigException("Election configuration is incomplete. Please contact an administrator.");
            }
            return hit.Id;
        }

        var result = new SueRoles(Find(_opt.Roles.Student), Find(_opt.Roles.Teacher), Find(_opt.Roles.Admin));
        _cache.Set(RolesCacheKey, result, CacheTtl);
        return result;
    }
}
