namespace ECafe.Domain.Entities;

public sealed class RestaurantCampaignTranslation : EntityTranslation
{
    public int RestaurantCampaignId { get; set; }
    public RestaurantCampaign RestaurantCampaign { get; set; } = null!;
    public string? Title { get; set; }
    public string? Body { get; set; }
}
