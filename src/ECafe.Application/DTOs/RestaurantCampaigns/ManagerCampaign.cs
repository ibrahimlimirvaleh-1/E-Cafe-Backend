namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record ManagerCampaign(int Id, int RestaurantId, string Title, string Body, int? ImageFileId,
    string? ImageUrl, bool IsPublished, int Version, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt, DateTimeOffset? PublishedAt,
    IReadOnlyList<CampaignTranslation>? Translations = null);
