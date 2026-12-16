using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.Customer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReservationSelectionController(IReservationSelectionService service) : BaseController
{
    [HttpGet(ReservationPreselectionRoutes.Selection)]
    public async Task<IActionResult> Get(int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, null, token));

    [HttpGet(ReservationPreselectionRoutes.History)]
    public async Task<IActionResult> History(int reservationId, CancellationToken token, int pageIndex = 1, int pageSize = 20)
        => Ok(await service.HistoryAsync(reservationId, null, pageIndex, pageSize, token));

    [HttpPut(ReservationPreselectionRoutes.Selection)]
    public async Task<IActionResult> Save(int reservationId, [FromBody] SaveReservationSelectionRequest body, CancellationToken token)
        => Ok(await service.SaveAsync(reservationId, body, token));

    [HttpGet(ReservationPreselectionRoutes.Request)]
    public async Task<IActionResult> GetRequest(int reservationId, Guid requestId, CancellationToken token)
        => Ok(await service.GetRequestAsync(reservationId, requestId, token));

    [HttpGet(ReservationPreselectionRoutes.CreationRequest)]
    public async Task<IActionResult> CreationRequest(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.GetCreationAsync(restaurantId, requestId, token));
}
