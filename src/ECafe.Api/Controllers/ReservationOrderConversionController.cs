using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[Authorize(Roles = "5")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReservationOrderConversionController(IReservationOrderConversionService service) : BaseController
{
    [HttpGet(ReservationOrderConversionRoutes.Customer)]
    public async Task<IActionResult> Get(int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, null, ReservationOfferAudience.Customer, token));
}
