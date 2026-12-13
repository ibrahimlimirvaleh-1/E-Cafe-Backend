using ECafe.Application.DTOs.Reservation.ArrivalOffer;

namespace ECafe.Application.DTOs.Reservation.Conversion;

public sealed record ReservationOrderConversionContext(int ReservationId, int RestaurantId, int? TableSessionId,
    bool CanConvert, string? UnavailableReasonCode, ReservationProductConsentResponse? CandidateConsent,
    ReservationOrderConversionResponse? Conversion, bool CanSendToKitchen);
