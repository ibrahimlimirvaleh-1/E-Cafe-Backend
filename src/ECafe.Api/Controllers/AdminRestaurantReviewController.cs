using ECafe.Api.Security;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Routes;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.SuperAdmin)]
[HasPermission(PermissionCode.ModerateRestaurantReviews)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class AdminRestaurantReviewController(IRestaurantReviewService service) : BaseController
{
    [HttpGet(RestaurantReviewRoutes.Admin)]
    public async Task<IActionResult> Page([FromQuery] int? restaurantId, [FromQuery] int? beforeVisitId, CancellationToken token)
        => Ok(await service.AdminAsync(restaurantId, beforeVisitId, token));

    [HttpGet(RestaurantReviewRoutes.AdminReports)]
    public async Task<IActionResult> Reports(int visitId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.ReportsAsync(visitId, beforeId, token));

    [HttpGet(RestaurantReviewRoutes.AdminHistory)]
    public async Task<IActionResult> History(int visitId, [FromQuery] long? beforeId, CancellationToken token)
        => Ok(await service.HistoryAsync(visitId, beforeId, token));

    [HttpGet(RestaurantReviewRoutes.AdminOperation)]
    public async Task<IActionResult> ByRequest(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, RestaurantReviewAccess.Admin, token));

    [HttpPut(RestaurantReviewRoutes.Moderate)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Moderate(int restaurantId, int visitId, [FromBody] ReviewModerationRequest body, CancellationToken token)
        => Ok(await service.ModerateAsync(restaurantId, visitId, body, token));
}
