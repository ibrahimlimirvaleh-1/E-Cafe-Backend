using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public class TableSession : AuditableSoftDeletableEntity<int>
{
    public int RestaurantId { get; set; }

    public int TableId { get; set; }

    public int? CustomerUserId { get; set; }

    public int? WaiterUserId { get; set; }

    public int? ReservationId { get; set; }
    public Guid? OpeningRequestId { get; set; }
    public int? PeopleCount { get; set; }
    public DateTime? MustVacateAt { get; set; }

    public int StatusId { get; set; }

    public DateTime OpenedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    public DateTime? CloseReviewDueAt { get; set; }
    public DateTime? CloseReviewNotifiedAt { get; set; }
    public DateTime? CloseReviewConfirmedAt { get; set; }
    public int? CloseReviewConfirmedByUserId { get; set; }
    public string? CloseReviewReason { get; set; }

    public string? Note { get; set; }

    public virtual User? CustomerUser { get; set; }

    public virtual ICollection<Order> Orders { get; set; } = new List<Order>();
    public virtual ICollection<Payment> Payments { get; set; } = new List<Payment>();

    public virtual Reservation? Reservation { get; set; }

    public virtual Restaurant Restaurant { get; set; } = null!;

    public virtual Status Status { get; set; } = null!;

    public virtual Table Table { get; set; } = null!;

    public virtual User? WaiterUser { get; set; }
}
