using ECafe.Application.DTOs.Reservation.Conversion;

namespace ECafe.Application.Services.Reservation.Abstract;

public interface IReservationOrderConversionService
{
    Task<ReservationOrderConversionContext> GetAsync(int reservationId, int? restaurantId, ReservationOfferAudience audience, CancellationToken token);
    Task<ReservationOrderConversionReceipt> ConvertAsync(int restaurantId, int reservationId, CreateReservationOrderConversionRequest request, CancellationToken token);
    Task<ReservationOrderConversionReceipt> GetRequestAsync(int restaurantId, int reservationId, Guid requestId, CancellationToken token);
}
