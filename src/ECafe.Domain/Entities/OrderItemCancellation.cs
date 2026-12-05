namespace ECafe.Domain.Entities;

public sealed class OrderItemCancellation
{
    public Guid RequestId { get; set; }
    public int RestaurantId { get; set; }
    public int OrderId { get; set; }
    public int ActorId { get; set; }
    public bool RequiresKitchenDecision { get; set; }
    public string Reason { get; set; } = "";
    public string SelectedItemsJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
