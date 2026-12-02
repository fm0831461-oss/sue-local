using Microsoft.EntityFrameworkCore;
using SchoolElections.Models;

namespace SchoolElections.Services;

// Focused internal helpers shared between ClassElectionService and SchoolElectionService.
internal static class ElectionGender
{
    public static string Opposite(string gender) => gender == "Male" ? "Female" : "Male";
    public static string PluralWord(string? gender) => gender == "Male" ? "boys" : "girls";
    public static string SingularWithArticle(string? gender) => gender == "Male" ? "a boy" : "a girl";
}

internal static class ElectionVoteHelpers
{
    public static async Task<Dictionary<long, int>> TallyPhaseVotesAsync(AppDbContext context, long phaseId)
    {
        var rows = await context.Votes.AsNoTracking()
            .Where(v => v.PhaseId == phaseId && v.CandidateId != null)
            .GroupBy(v => v.CandidateId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToListAsync();
        return rows.ToDictionary(r => r.Id, r => r.Count);
    }

    public static List<long> TopCandidates(Dictionary<long, int> tally, IEnumerable<long> among)
    {
        var rows = among.Where(tally.ContainsKey).ToList();
        if (rows.Count == 0) return new List<long>();
        var max = rows.Max(id => tally[id]);
        return rows.Where(id => tally[id] == max).ToList();
    }

    public static List<long> TopCandidates(Dictionary<long, int> tally)
    {
        if (tally.Count == 0) return new List<long>();
        var max = tally.Values.Max();
        return tally.Where(t => t.Value == max).Select(t => t.Key).ToList();
    }

    public static async Task<HashSet<long>> GetVoterIdsAsync(AppDbContext context, IReadOnlyCollection<long> phaseIds)
    {
        if (phaseIds.Count == 0) return new HashSet<long>();
        var ids = await context.Votes.AsNoTracking()
            .Where(v => v.PhaseId != null && phaseIds.Contains(v.PhaseId.Value) && v.VoterId != null)
            .Select(v => v.VoterId!.Value)
            .Distinct()
            .ToListAsync();
        return ids.ToHashSet();
    }

    public static async Task<bool> HasVoterSubmittedAsync(AppDbContext context, long voterId, IReadOnlyCollection<long> phaseIds)
    {
        if (phaseIds.Count == 0) return false;
        return await context.Votes.AsNoTracking()
            .AnyAsync(v => v.VoterId == voterId && v.PhaseId != null && phaseIds.Contains(v.PhaseId.Value));
    }
}
