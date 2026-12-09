using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public partial class Reservation : AuditableSoftDeletableEntity<int>
{

    public int RestaurantId { get; set; }

    public int CustomerUserId { get; set; }

    public Guid? PreselectionRequestId { get; set; }
    public string? PreselectionRequestHash { get; set; }
    public ICollection<ReservationSelectionRevision> SelectionRevisions { get; set; } = new List<ReservationSelectionRevision>();

    public int TableId { get; set; }

    public int? WaiterUserId { get; set; }

    public int PeopleCount { get; set; }

    public int StatusId { get; set; }

    public decimal DepositAmount { get; set; }

    public int CancellationWindowMinutes { get; set; }

    public DateTime? CancellationDeadline { get; set; }

    public DateTime? CancellationGraceDeadlineAt { get; set; }

    public virtual ReservationArrivalAdjustment? ArrivalAdjustment { get; set; }

    public DateTime ReservedAt { get; set; }

    public DateTime? ReservationArrivalCutoffAt { get; set; }

    public DateTime NoShowDeadlineAt { get; set; }

    // Set only when this reservation is accepted before another reservation on the same table.
    public DateTime? MustVacateAt { get; set; }

    public DateTime? HoldExpiresAt { get; set; }

    public DateTime? RestaurantResponseExpiresAt { get; set; }

    public DateTime? PaymentSubmittedAt { get; set; }

    public DateTime? ConfirmedAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public DateTime? RejectedAt { get; set; }

    public bool? RefundEligible { get; set; }

    public DateTime? NoShowAt { get; set; }

    public DateTime? PaidAt { get; set; }

    public DateTime? SeatedAt { get; set; }

    public DateTime? ArrivedAt { get; set; }

    public int? ArrivedByUserId { get; set; }

    public DateTime? WaitingEscalatedAt { get; set; }

    public ECafe.Domain.Enums.ReservationDepartureReason? DepartureReason { get; set; }

    public DateTime? CompletedAt { get; set; }

    public int? CheckedInByUserId { get; set; }

    public int? CancelledByUserId { get; set; }

    public int? NoShowByUserId { get; set; }

    public int? CompletedByUserId { get; set; }

    public string? Note { get; set; }

    public string? CancelReason { get; set; }

    public string? RejectReason { get; set; }

    public virtual User? CancelledByUser { get; set; }

    public virtual User? CheckedInByUser { get; set; }

    public virtual User? ArrivedByUser { get; set; }

    public virtual User? CompletedByUser { get; set; }

    public virtual User CustomerUser { get; set; } = null!;

    public virtual ICollection<Order> Orders { get; set; } = new List<Order>();

    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();

    public virtual ICollection<ReservationPaymentProof> PaymentProofs { get; set; } = new List<ReservationPaymentProof>();

    public virtual ICollection<ReservationPaymentInstruction> PaymentInstructions { get; set; } = new List<ReservationPaymentInstruction>();

    public virtual ICollection<ReservationRefund> Refunds { get; set; } = new List<ReservationRefund>();

    public virtual ICollection<ReservationStatusHistory> StatusHistory { get; set; } = new List<ReservationStatusHistory>();

    public virtual ICollection<TableSession> TableSessions { get; set; } = new List<TableSession>();

    public virtual User? NoShowByUser { get; set; }

    public virtual Restaurant Restaurant { get; set; } = null!;

    public virtual Status Status { get; set; } = null!;

    public virtual Table Table { get; set; } = null!;

    public virtual User? WaiterUser { get; set; }
}
