namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record PublicCampaignSummary(int ActiveCount, PublicCampaign? Latest)
{
    public static PublicCampaignSummary Empty { get; } = new(0, null);
}
