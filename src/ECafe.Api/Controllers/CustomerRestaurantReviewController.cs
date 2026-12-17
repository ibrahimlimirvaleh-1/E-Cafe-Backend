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

[RequireRole(RoleCode.Customer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class CustomerRestaurantReviewController(IRestaurantReviewService service) : BaseController
{
    [HttpGet(RestaurantReviewRoutes.CustomerMe)]
    public async Task<IActionResult> Me(int restaurantId, [FromQuery] int? beforeVisitId, CancellationToken token)
        => Ok(await service.CustomerAsync(restaurantId, beforeVisitId, token));

    [HttpGet(RestaurantReviewRoutes.CustomerReactions)]
    public async Task<IActionResult> Reactions(int restaurantId, [FromQuery] int[] reviewIds, CancellationToken token)
        => Ok(await service.ReactionsAsync(restaurantId, reviewIds, token));

    [HttpGet(RestaurantReviewRoutes.CustomerOperation)]
    public async Task<IActionResult> ByRequest(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, RestaurantReviewAccess.Customer, token));

    [HttpPost(RestaurantReviewRoutes.Customer)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Create(int restaurantId, [FromBody] ReviewWriteRequest body, CancellationToken token)
        => Ok(await service.CreateAsync(restaurantId, body, token));

    [HttpPut(RestaurantReviewRoutes.CustomerDetail)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Edit(int restaurantId, int reviewId, [FromBody] ReviewEditRequest body, CancellationToken token)
        => Ok(await service.EditAsync(restaurantId, reviewId, body, token));

    [HttpPost(RestaurantReviewRoutes.CustomerDelete)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Delete(int restaurantId, int reviewId, [FromBody] ReviewVersionRequest body, CancellationToken token)
        => Ok(await service.DeleteAsync(restaurantId, reviewId, body, token));

    [HttpPut(RestaurantReviewRoutes.Like)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Like(int restaurantId, int reviewId, [FromBody] ReviewLikeRequest body, CancellationToken token)
        => Ok(await service.LikeAsync(restaurantId, reviewId, body, token));
}
