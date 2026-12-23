namespace ECafe.Domain.Entities;

public sealed class ManualSettlementOperation
{
    public int ActorUserId { get; set; }
    public Guid RequestId { get; set; }
    public int RestaurantId { get; set; }
    public int TableSessionId { get; set; }
    public string Body { get; set; } = null!;
    public string Result { get; set; } = null!;
    public DateTime RecordedAtUtc { get; set; }
}
