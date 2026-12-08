using ECafe.Api.Security;
using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicReservationPreselectionController(IReservationPreselectionService service) : BaseController
{
    [HttpGet(ReservationPreselectionRoutes.Public)]
    public async Task<IActionResult> Get(int restaurantId, CancellationToken token)
        => Ok(await service.GetPublicAsync(restaurantId, token));
}
