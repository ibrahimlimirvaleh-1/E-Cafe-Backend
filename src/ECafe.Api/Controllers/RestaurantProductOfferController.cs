using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.ManageReservations)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RestaurantProductOfferController(IReservationProductOfferService service) : BaseController
{
    [HttpGet(ReservationProductOfferRoutes.RestaurantContext)]
    public async Task<IActionResult> Get(int restaurantId, int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, restaurantId, ReservationOfferAudience.Restaurant, token));

    [HttpGet(ReservationProductOfferRoutes.RestaurantHistory)]
    public async Task<IActionResult> History(int restaurantId, int reservationId, CancellationToken token, int pageIndex = 1, int pageSize = 20)
        => Ok(await service.HistoryAsync(reservationId, restaurantId, ReservationOfferAudience.Restaurant, pageIndex, pageSize, token));
}
