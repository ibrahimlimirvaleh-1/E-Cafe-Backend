using ECafe.Api.Security;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Routes;
using ECafe.Application.Services.RestaurantReviews;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class RestaurantReviewReactionController(IRestaurantReviewService service) : BaseController
{
    [HttpGet(RestaurantReviewRoutes.Reactions)]
    public async Task<IActionResult> Reactions(int restaurantId, [FromQuery] int[] reviewIds, CancellationToken token)
        => Ok(await service.ReactionsAsync(restaurantId, reviewIds, token));

    [HttpPut(RestaurantReviewRoutes.Like)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Like(int restaurantId, int reviewId, [FromBody] ReviewLikeRequest body, CancellationToken token)
        => Ok(await service.LikeAsync(restaurantId, reviewId, body, token));

    [HttpGet(RestaurantReviewRoutes.ReactionOperation)]
    public async Task<IActionResult> ByRequest(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, RestaurantReviewAccess.Reaction, token));
}
