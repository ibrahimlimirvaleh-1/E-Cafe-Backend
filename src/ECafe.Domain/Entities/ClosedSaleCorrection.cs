namespace ECafe.Domain.Entities;

public sealed class ClosedSaleCorrection
{
    public int Id { get; set; }
    public Guid RequestId { get; set; }
    public int ActorUserId { get; set; }
    public int RestaurantId { get; set; }
    public int TableSessionId { get; set; }
    public int OrderId { get; set; }
    public int OrderItemId { get; set; }
    public int SalesWaiterId { get; set; }
    public int Quantity { get; set; }
    public int ExpectedRemainingQuantity { get; set; }
    public decimal SalesReduction { get; set; }
    public decimal CommissionRate { get; set; }
    public decimal CommissionReduction { get; set; }
    public string Kind { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public DateTime RecordedAtUtc { get; set; }
}
