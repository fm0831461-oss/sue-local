namespace SchoolElections.DTOs;

public class VotingStatusDto
{
    public string Phase { get; set; } = string.Empty;
    public string Stage { get; set; } = string.Empty;
    public string StageLabel { get; set; } = string.Empty;
    public int StageNumber { get; set; }
    public DateTimeOffset? VotingDeadline { get; set; }
    public string RoundType { get; set; } = "Normal";     // Normal | Revote
    public int RoundNumber { get; set; } = 1;
    public bool HasSubmittedThisRound { get; set; }
}
