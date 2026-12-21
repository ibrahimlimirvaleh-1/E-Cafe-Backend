namespace ECafe.Domain.Entities;

public sealed class RestaurantDiscovery
{
    public int RestaurantId { get; set; }
    public string RestaurantName { get; set; } = null!;
    public DateTime PublishedAt { get; set; }
    public int AudienceMaxUserId { get; set; }
    public int CursorUserId { get; set; }
    public DateTime? CompletedAt { get; set; }
}
