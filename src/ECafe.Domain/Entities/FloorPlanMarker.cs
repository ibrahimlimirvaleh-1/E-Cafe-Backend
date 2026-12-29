namespace ECafe.Domain.Entities;

public sealed class FloorPlanMarker
{
    public int RestaurantId { get; set; }
    public int TableId { get; set; }
    public decimal X { get; set; }
    public decimal Y { get; set; }
}
