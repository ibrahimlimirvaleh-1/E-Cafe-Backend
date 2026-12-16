namespace ECafe.Application.DTOs.RestaurantCampaigns;

public sealed record PublicCampaign(int Id, int RestaurantId, string Title, string Body, string? ImageUrl, DateTimeOffset PublishedAt);
