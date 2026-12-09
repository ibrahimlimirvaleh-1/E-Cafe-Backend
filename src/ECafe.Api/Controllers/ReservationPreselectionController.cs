using ECafe.Api.Security;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.EditRestaurantInfo)]
[RequireActiveRestaurantContract]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReservationPreselectionController(IReservationPreselectionService service) : BaseController
{
    [HttpGet(ReservationPreselectionRoutes.Setting)]
    public async Task<IActionResult> Get(int restaurantId, CancellationToken token)
        => Ok(await service.GetAsync(restaurantId, token));

    [HttpPut(ReservationPreselectionRoutes.Setting)]
    [RequestSizeLimit(1024)]
    [EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
    public async Task<IActionResult> Set(int restaurantId, [FromBody] SetPreselectionSettingRequest body, CancellationToken token)
        => Ok(await service.SetAsync(restaurantId, body, token));
}
