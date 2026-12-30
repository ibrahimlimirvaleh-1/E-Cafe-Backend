using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public partial class Order : AuditableSoftDeletableEntity<int>
{
    public int RestaurantId { get; set; }

    public int TableId { get; set; }

    public int? TableSessionId { get; set; }

    public int? ReservationId { get; set; }

    public int? CustomerUserId { get; set; }

    public int? WaiterUserId { get; set; }

    public int StatusId { get; set; }

    public DateTime OpenedAt { get; set; }

    public DateTime? ScheduledKitchenTime { get; set; }

    public bool UsesWaiterPreparation { get; set; }

    public DateTime? SentToKitchenAt { get; set; }
    public DateTime? StockReservedAt { get; set; }

    public DateTime? AcceptedAt { get; set; }

    public int? AcceptedByUserId { get; set; }

    public DateTime? PreparingAt { get; set; }

    public int? PreparingByUserId { get; set; }

    public DateTime? ReadyAt { get; set; }

    public int? ReadyByUserId { get; set; }

    public DateTime? ServedAt { get; set; }
    public int? CommissionWaiterId { get; internal set; }
    public decimal? CommissionRatePercent { get; internal set; }
    public DateTime? CommissionAccruedAt { get; internal set; }

    public DateTime? ClosedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public int? CancelledByUserId { get; set; }

    public string? CancellationReason { get; set; }

    public int SourceId { get; set; }

    public string? Note { get; set; }

    public Guid? CreationRequestId { get; set; }

    public string? CreationRequestHash { get; set; }

    public virtual ICollection<OrderItem> OrderItems { get; set; } = new List<OrderItem>();

    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();

    public virtual User? CustomerUser { get; set; }

    public virtual Reservation? Reservation { get; set; }

    public virtual Restaurant Restaurant { get; set; } = null!;

    public virtual Status Status { get; set; } = null!;

    public virtual Table Table { get; set; } = null!;

    public virtual TableSession? TableSession { get; set; }

    public virtual OrderCancellationRequest? CancellationRequest { get; set; }

    public virtual User? WaiterUser { get; set; }

}
