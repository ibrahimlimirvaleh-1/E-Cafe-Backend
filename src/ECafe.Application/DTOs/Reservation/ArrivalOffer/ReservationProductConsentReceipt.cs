namespace ECafe.Application.DTOs.Reservation.ArrivalOffer;

public sealed record ReservationProductConsentReceipt(Guid RequestId, ReservationProductConsentResponse Consent,
    ReservationProductOfferContext Context);
