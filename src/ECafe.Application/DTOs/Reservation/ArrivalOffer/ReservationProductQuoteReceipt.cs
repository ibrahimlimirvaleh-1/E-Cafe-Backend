namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductQuoteReceipt(Guid RequestId, int AppliedOfferId, long AppliedOfferRevision,
    ReservationProductOfferContext Context);
