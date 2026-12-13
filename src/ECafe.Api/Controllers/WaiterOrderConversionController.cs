using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.ManageOrders)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WaiterOrderConversionController(IReservationOrderConversionService service) : BaseController
{
    [HttpGet(ReservationOrderConversionRoutes.Waiter)]
    public async Task<IActionResult> Get(int restaurantId, int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, token));

    [HttpPost(ReservationOrderConversionRoutes.Waiter)]
    public async Task<IActionResult> Convert(int restaurantId, int reservationId, [FromBody] CreateReservationOrderConversionRequest body, CancellationToken token)
        => Ok(await service.ConvertAsync(restaurantId, reservationId, body, token));

    [HttpGet(ReservationOrderConversionRoutes.Request)]
    public async Task<IActionResult> GetRequest(int restaurantId, int reservationId, Guid requestId, CancellationToken token)
        => Ok(await service.GetRequestAsync(restaurantId, reservationId, requestId, token));
}
