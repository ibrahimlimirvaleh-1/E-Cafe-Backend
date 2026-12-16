using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.Customer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReservationOrderConversionController(IReservationOrderConversionService service) : BaseController
{
    [HttpGet(ReservationOrderConversionRoutes.Customer)]
    public async Task<IActionResult> Get(int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, null, ReservationOfferAudience.Customer, token));
}
