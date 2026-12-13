namespace ECafe.Application.DTOs.Reservation.Conversion;

public sealed record ReservationOrderConversionReceipt(Guid RequestId, bool IsReplay, ReservationOrderConversionContext Context);
