namespace ECafe.Domain.Entities;

public sealed class FloorPlanOperation
{
    public int ActorUserId { get; set; }
    public Guid RequestId { get; set; }
    public int RestaurantId { get; set; }
    public string Kind { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public int Version { get; set; }
    public bool Enabled { get; set; }
    public bool HasPlan { get; set; }
    public DateTime CreatedAt { get; set; }
}
