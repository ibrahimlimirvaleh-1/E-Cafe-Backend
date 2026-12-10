using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.RecordReservationArrival)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WaiterProductOfferController(IReservationProductOfferService service) : BaseController
{
    [HttpGet(ReservationProductOfferRoutes.WaiterContext)]
    public async Task<IActionResult> Get(int restaurantId, int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, token));
}
