namespace ECafe.Domain.Entities;

public sealed class TablePanoramaOperation
{
    public int ActorUserId { get; set; }
    public Guid RequestId { get; set; }
    public int RestaurantId { get; set; }
    public int? TableId { get; set; }
    public string Kind { get; set; } = null!;
    public string Body { get; set; } = null!;
    public int Version { get; set; }
    public bool? Enabled { get; set; }
    public bool? HasPanorama { get; set; }
    public DateTime CreatedAt { get; set; }
}
