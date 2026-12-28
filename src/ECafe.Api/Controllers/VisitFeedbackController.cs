using ECafe.Api.Security;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.DTOs.VisitReviews;
using ECafe.Application.Routes;
using ECafe.Application.Services.VisitReviews;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class VisitFeedbackController(VisitFeedbackManager service) : BaseController
{
    [AllowAnonymous]
    [HttpGet(VisitFeedbackRoutes.PublicService)]
    public async Task<IActionResult> PublicService(int restaurantId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.PublicAsync(restaurantId, null, beforeId, token));

    [AllowAnonymous]
    [HttpGet(VisitFeedbackRoutes.PublicFood)]
    public async Task<IActionResult> PublicFood(int restaurantId, int itemId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.PublicAsync(restaurantId, itemId, beforeId, token));

    [RequireRole(RoleCode.Customer)]
    [HttpGet(VisitFeedbackRoutes.Visit)]
    public async Task<IActionResult> Visit(int restaurantId, int visitId, [FromQuery] int? beforeItemId, CancellationToken token)
        => Ok(await service.CustomerAsync(restaurantId, visitId, beforeItemId, token));

    [RequireRole(RoleCode.Customer)]
    [HttpPost(VisitFeedbackRoutes.Visit)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Create(int restaurantId, int visitId, [FromBody] VisitFeedbackCreateRequest request, CancellationToken token)
        => Ok(await service.CreateAsync(restaurantId, visitId, request, token));

    [RequireRole(RoleCode.Customer)]
    [HttpPut(VisitFeedbackRoutes.Mine)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Edit(int restaurantId, int reviewId, [FromBody] ReviewEditRequest request, CancellationToken token)
        => Ok(await service.EditAsync(restaurantId, reviewId, request, token));

    [RequireRole(RoleCode.Customer)]
    [HttpPost(VisitFeedbackRoutes.Delete)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Delete(int restaurantId, int reviewId, [FromBody] ReviewVersionRequest request, CancellationToken token)
        => Ok(await service.DeleteAsync(restaurantId, reviewId, request, token));

    [RequireRole(RoleCode.Customer)]
    [HttpGet(VisitFeedbackRoutes.Reactions)]
    public async Task<IActionResult> Reactions(int restaurantId, [FromQuery] int[] reviewIds, CancellationToken token)
        => Ok(await service.ReactionsAsync(restaurantId, reviewIds, token));

    [RequireRole(RoleCode.Customer)]
    [HttpPut(VisitFeedbackRoutes.Like)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Like(int restaurantId, int reviewId, [FromBody] ReviewLikeRequest request, CancellationToken token)
        => Ok(await service.LikeAsync(restaurantId, reviewId, request, token));

    [HttpGet(VisitFeedbackRoutes.Operation)]
    public async Task<IActionResult> Operation(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, token));

    [HasPermission(PermissionCode.EditRestaurantInfo)]
    [RequireActiveRestaurantContract]
    [HttpGet(VisitFeedbackRoutes.Management)]
    public async Task<IActionResult> Management(int restaurantId, [FromQuery] string? kind, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.ManagementAsync(restaurantId, kind, beforeId, token));

    [HasPermission(PermissionCode.EditRestaurantInfo)]
    [RequireActiveRestaurantContract]
    [HttpPost(VisitFeedbackRoutes.Reply)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Reply(int restaurantId, int reviewId, [FromBody] VisitFeedbackReplyRequest request, CancellationToken token)
        => Ok(await service.ReplyAsync(restaurantId, reviewId, request, token));

    [HasPermission(PermissionCode.EditRestaurantInfo)]
    [RequireActiveRestaurantContract]
    [HttpPost(VisitFeedbackRoutes.Report)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Report(int restaurantId, int reviewId, [FromBody] ReviewReportRequest request, CancellationToken token)
        => Ok(await service.ReportAsync(restaurantId, reviewId, request, token));

    [RequireRole(RoleCode.SuperAdmin)]
    [HasPermission(PermissionCode.ModerateRestaurantReviews)]
    [HttpGet(VisitFeedbackRoutes.Admin)]
    public async Task<IActionResult> Admin([FromQuery] int? restaurantId, [FromQuery] string? kind, [FromQuery] int? beforeTargetId, CancellationToken token)
        => Ok(await service.AdminAsync(restaurantId, kind, beforeTargetId, token));

    [RequireRole(RoleCode.SuperAdmin)]
    [HasPermission(PermissionCode.ModerateRestaurantReviews)]
    [HttpGet(VisitFeedbackRoutes.AdminReports)]
    public async Task<IActionResult> Reports(int restaurantId, int targetId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.ReportsAsync(restaurantId, targetId, beforeId, token));

    [RequireRole(RoleCode.SuperAdmin)]
    [HasPermission(PermissionCode.ModerateRestaurantReviews)]
    [HttpGet(VisitFeedbackRoutes.AdminHistory)]
    public async Task<IActionResult> History(int restaurantId, int targetId, [FromQuery] long? beforeId, CancellationToken token)
        => Ok(await service.HistoryAsync(restaurantId, targetId, beforeId, token));

    [RequireRole(RoleCode.SuperAdmin)]
    [HasPermission(PermissionCode.ModerateRestaurantReviews)]
    [HttpPut(VisitFeedbackRoutes.Visibility)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Visibility(int restaurantId, int targetId, [FromBody] ReviewModerationRequest request, CancellationToken token)
        => Ok(await service.ModerateAsync(restaurantId, targetId, request, token));
}
