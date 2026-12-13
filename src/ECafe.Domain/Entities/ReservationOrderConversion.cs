using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReservationOrderConversion : BaseEntity<int>
{
    public int ReservationId { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int ConsentId { get; set; }
    public ReservationProductConsent Consent { get; set; } = null!;
    public int TableSessionId { get; set; }
    public int ActorUserId { get; set; }
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
}
