namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record CampaignEmailPreferenceRequest(bool? EmailEnabled, int? ExpectedVersion);
