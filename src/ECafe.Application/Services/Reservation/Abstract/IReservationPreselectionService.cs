using ECafe.Application.DTOs.Reservation;

namespace ECafe.Application.Services.Reservation.Abstract;

public interface IReservationPreselectionService
{
    Task<PreselectionSettingResponse> GetAsync(int restaurantId, CancellationToken token);
    Task<PreselectionSettingResponse> SetAsync(int restaurantId, SetPreselectionSettingRequest request, CancellationToken token);
    Task<PublicPreselectionResponse> GetPublicAsync(int restaurantId, CancellationToken token);
}
