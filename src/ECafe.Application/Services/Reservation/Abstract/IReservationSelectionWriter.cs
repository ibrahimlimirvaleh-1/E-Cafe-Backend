using ECafe.Application.DTOs.Reservation;

namespace ECafe.Application.Services.Reservation.Abstract;

public interface IReservationSelectionWriter
{
    Task<Domain.Entities.Reservation?> FindCreationAsync(int restaurantId, CreateReservationRequest request, CancellationToken token);
    Task AttachInitialAsync(Domain.Entities.Reservation reservation, CreateReservationRequest request, CancellationToken token);
}
