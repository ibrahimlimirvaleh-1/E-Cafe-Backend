namespace ECafe.Domain.Entities;

public sealed class OrderRefundLine
{
    public int OrderRefundId { get; set; }
    public int OrderItemId { get; set; }
    public string NameSnapshot { get; set; } = "";
    public int Quantity { get; set; }
    public decimal Amount { get; set; }
}
