using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class CampaignPublication : BaseEntity<int>
{
    public int CampaignId { get; set; }
    public RestaurantCampaign Campaign { get; set; } = null!;
    public int CampaignVersion { get; set; }
    public DateTime PublishedAt { get; set; }
    public string SnapshotJson { get; set; } = "";
    public int AudienceMaxUserId { get; set; }
    public int CursorUserId { get; set; }
    public DateTime? CompletedAt { get; set; }
}
