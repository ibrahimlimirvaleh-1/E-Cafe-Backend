using ECafe.Application.DTOs.FloorPlans;
using ECafe.Api.Security;
using ECafe.Application.Routes;
using ECafe.Application.Services.FloorPlans;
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
public sealed class ManagerFloorPlanController(FloorPlanManager service) : BaseController
{
    [HttpGet(FloorPlanRoutes.Manager)]
    public async Task<IActionResult> Context(int restaurantId, CancellationToken token)
        => Ok(await service.ManagerAsync(restaurantId, token));

    [HttpGet(FloorPlanRoutes.ManagerImage)]
    [EnableRateLimiting(RateLimitPolicyNames.FileDownload)]
    public async Task<IActionResult> Image(int restaurantId, int version, CancellationToken token)
    {
        var image = await service.ImageAsync(restaurantId, version, manager: true, token);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }

    [HttpPut(FloorPlanRoutes.ManagerReplace)]
    [HasPermission(PermissionCode.EditRestaurantInfo)]
    [RequestSizeLimit(FloorPlanMediaPolicy.MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Replace(int restaurantId, [FromForm] Guid requestId,
        [FromForm, Microsoft.AspNetCore.Mvc.ModelBinding.BindRequired] int expectedVersion, IFormFile? image, CancellationToken token)
        => Ok(await service.ReplaceAsync(restaurantId, requestId, expectedVersion, image, token));

    [HttpPut(FloorPlanRoutes.ManagerPoints)]
    [HasPermission(PermissionCode.EditRestaurantInfo)]
    [RequestSizeLimit(65536)]
    public async Task<IActionResult> Points(int restaurantId, [FromBody] FloorPlanPointsRequest body, CancellationToken token)
        => Ok(await service.SetPointsAsync(restaurantId, body, token));

    [HttpDelete(FloorPlanRoutes.Manager)]
    [HasPermission(PermissionCode.EditRestaurantInfo)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Delete(int restaurantId, [FromBody] FloorPlanDeleteRequest body, CancellationToken token)
        => Ok(await service.DeleteAsync(restaurantId, body, token));

    [HttpGet(FloorPlanRoutes.ManagerOperation)]
    [HasPermission(PermissionCode.EditRestaurantInfo)]
    public async Task<IActionResult> Operation(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, manager: true, token));
}
