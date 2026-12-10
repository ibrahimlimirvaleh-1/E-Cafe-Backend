using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReservationProductConsent : BaseEntity<int>
{
    public int ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public int OfferId { get; set; }
    public ReservationProductOffer Offer { get; set; } = null!;
    public Guid RequestId { get; set; }
    public string RequestHash { get; set; } = null!;
    public int ActorUserId { get; set; }
    public DateTime AcceptedAt { get; set; }
}
