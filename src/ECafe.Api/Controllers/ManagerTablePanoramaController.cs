using ECafe.Api.Security;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Routes;
using ECafe.Application.Services.TablePanoramas;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.ViewRestaurantInfo)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class ManagerTablePanoramaController(ITablePanoramaService service) : BaseController
{
    [HttpGet(TablePanoramaRoutes.Manager)]
    public async Task<IActionResult> Context(int restaurantId, CancellationToken token)
        => Ok(await service.ContextAsync(restaurantId, true, token));

    [HttpGet(TablePanoramaRoutes.ManagerImage)]
    [EnableRateLimiting(RateLimitPolicyNames.FileDownload)]
    public async Task<IActionResult> Image(int restaurantId, int tableId, int version, CancellationToken token)
    {
        var image = await service.ImageAsync(restaurantId, tableId, version, "manager", token);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }
}
