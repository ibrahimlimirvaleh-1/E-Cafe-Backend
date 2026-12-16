namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record ManagerCampaignPage(IReadOnlyList<ManagerCampaign> Items, bool HasMore, int? NextBeforeId, CampaignLimits Limits);
