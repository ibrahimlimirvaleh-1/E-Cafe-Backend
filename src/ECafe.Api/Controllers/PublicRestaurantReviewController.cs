using ECafe.Api.Security;
using ECafe.Application.Routes;
using ECafe.Application.Services.RestaurantReviews;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class PublicRestaurantReviewController(IRestaurantReviewService service) : BaseController
{
    [HttpGet(RestaurantReviewRoutes.Public)]
    public async Task<IActionResult> Page(int restaurantId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.PublicPageAsync(restaurantId, beforeId, token));
}
