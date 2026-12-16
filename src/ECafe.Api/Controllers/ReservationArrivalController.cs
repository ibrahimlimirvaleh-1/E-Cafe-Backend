using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Mvc;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.Customer)]
public sealed class ReservationArrivalController(IReservationArrivalService service) : BaseController
{
    [HttpGet(ApiRoutes.ReservationArrival.Get)]
    public async Task<IActionResult> Get(int reservationId, CancellationToken cancellationToken)
        => Ok(await service.GetOptionsAsync(reservationId, cancellationToken));
}
