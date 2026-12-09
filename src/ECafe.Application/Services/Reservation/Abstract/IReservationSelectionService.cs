using ECafe.Application.DTOs.Reservation;
using ECafe.Shared.DTOs;

namespace ECafe.Application.Services.Reservation.Abstract;

public interface IReservationSelectionService
{
    Task<ReservationSelectionResponse> GetAsync(int reservationId, int? restaurantId, CancellationToken token);
    Task<PaginatedList<ReservationSelectionHistoryResponse>> HistoryAsync(int reservationId, int? restaurantId, int pageIndex, int pageSize, CancellationToken token);
    Task<ReservationSelectionSaveResponse> SaveAsync(int reservationId, SaveReservationSelectionRequest request, CancellationToken token);
    Task<ReservationSelectionSaveResponse> GetRequestAsync(int reservationId, Guid requestId, CancellationToken token);
    Task<ReservationSelectionCreationResponse> GetCreationAsync(int restaurantId, Guid requestId, CancellationToken token);
}
