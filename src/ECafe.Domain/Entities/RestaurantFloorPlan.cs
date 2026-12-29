namespace ECafe.Domain.Entities;

public sealed class RestaurantFloorPlan
{
    public int RestaurantId { get; set; }
    public Restaurant Restaurant { get; set; } = null!;
    public bool Enabled { get; set; }
    public int Version { get; set; }
    public FloorPlanImage? Image { get; set; }
}
