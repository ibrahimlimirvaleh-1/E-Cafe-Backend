namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record CampaignCreateRequest(Guid RequestId, string Title, string Body, int? ImageFileId,
    IReadOnlyList<CampaignTranslation>? Translations = null);
