namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record CampaignUpdateRequest(int ExpectedVersion, string Title, string Body, int? ImageFileId,
    IReadOnlyList<CampaignTranslation>? Translations = null);
