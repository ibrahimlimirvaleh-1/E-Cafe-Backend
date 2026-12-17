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

[Authorize]
[HasPermission(PermissionCode.EditRestaurantInfo)]
[RequireActiveRestaurantContract]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class ManagerRestaurantReviewController(IRestaurantReviewService service) : BaseController
{
    [HttpGet(RestaurantReviewRoutes.Manager)]
    public async Task<IActionResult> Page(int restaurantId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.ManagerAsync(restaurantId, beforeId, token));

    [HttpGet(RestaurantReviewRoutes.ManagerOperation)]
    public async Task<IActionResult> ByRequest(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, RestaurantReviewAccess.Manager, token));

    [HttpPut(RestaurantReviewRoutes.Reply)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Reply(int restaurantId, int reviewId, [FromBody] ReviewReplyRequest body, CancellationToken token)
        => Ok(await service.ReplyAsync(restaurantId, reviewId, body, token));

    [HttpPost(RestaurantReviewRoutes.DeleteReply)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> DeleteReply(int restaurantId, int reviewId, [FromBody] ReviewVersionRequest body, CancellationToken token)
        => Ok(await service.DeleteReplyAsync(restaurantId, reviewId, body, token));

    [HttpPost(RestaurantReviewRoutes.Report)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Report(int restaurantId, int reviewId, [FromBody] ReviewReportRequest body, CancellationToken token)
        => Ok(await service.ReportAsync(restaurantId, reviewId, body, token));
}
