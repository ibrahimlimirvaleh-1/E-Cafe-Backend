using ECafe.Api.Security;
using ECafe.Application.Routes;
using ECafe.Application.Services.FloorPlans;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class PublicFloorPlanController(FloorPlanManager service) : BaseController
{
    [HttpGet(FloorPlanRoutes.Public)]
    public async Task<IActionResult> Context(int restaurantId, CancellationToken token)
        => Ok(await service.PublicAsync(restaurantId, token));

    [HttpGet(FloorPlanRoutes.PublicImage)]
    [EnableRateLimiting(RateLimitPolicyNames.FileDownload)]
    public async Task<IActionResult> Image(int restaurantId, int version, CancellationToken token)
    {
        var image = await service.ImageAsync(restaurantId, version, manager: false, token);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }
}
