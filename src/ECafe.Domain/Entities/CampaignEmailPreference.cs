namespace ECafe.Domain.Entities;

public sealed class CampaignEmailPreference
{
    public int UserId { get; set; }
    public bool EmailEnabled { get; set; } = true;
    public int Version { get; set; } = 1;
    public DateTime UpdatedAt { get; set; }
}
