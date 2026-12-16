namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record PublicCampaignPage(IReadOnlyList<PublicCampaign> Items, bool HasMore, int? NextBeforeId);
