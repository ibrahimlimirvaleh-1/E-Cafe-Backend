using ECafe.Application.DTOs.Order;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;

namespace ECafe.Application.DTOs.Reservation.Conversion;

public sealed record ReservationOrderConversionResponse(int Id, int ReservationId, Guid RequestId, DateTime CreatedAt,
    int ActorUserId, int TableSessionId, ReservationProductConsentResponse Accepted, SessionOrderResponse Order);
