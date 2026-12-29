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

[RequireRole(RoleCode.SuperAdmin)]
[HasPermission(PermissionCode.EditRestaurantInfo)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class AdminFloorPlanController(FloorPlanManager service) : BaseController
{
    [HttpGet(FloorPlanRoutes.Admin)]
    public async Task<IActionResult> Context(int restaurantId, CancellationToken token)
        => Ok(await service.AdminAsync(restaurantId, token));

    [HttpPut(FloorPlanRoutes.AdminSetting)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Setting(int restaurantId, [FromBody] FloorPlanSettingRequest body, CancellationToken token)
        => Ok(await service.SetAsync(restaurantId, body, token));

    [HttpGet(FloorPlanRoutes.AdminOperation)]
    public async Task<IActionResult> Operation(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, manager: false, token));
}
