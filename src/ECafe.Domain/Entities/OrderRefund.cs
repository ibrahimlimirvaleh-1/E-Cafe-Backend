using ECafe.Domain.Entities.Base;
using ECafe.Domain.Enums;
using ECafe.Domain.Constants;

namespace ECafe.Domain.Entities;

public sealed class OrderRefund : AuditableSoftDeletableEntity<int>
{
    public int RestaurantId { get; set; }
    public int OrderId { get; set; }
    public int TableSessionId { get; set; }
    public int SourcePaymentId { get; set; }
    public int ActorUserId { get; set; }
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = "";
    public string QuoteFingerprint { get; set; } = "";
    public string Reason { get; set; } = "";
    public string ManagerNote { get; set; } = "";
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = CurrencyCodes.Azn;
    public bool IsTest { get; set; }
    public OrderRefundState State { get; set; }
    public string ProviderReference { get; set; } = "";
    public DateTime RequestedAt { get; set; }
    public DateTime LastCheckedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public ICollection<OrderRefundLine> Lines { get; set; } = new List<OrderRefundLine>();
}
