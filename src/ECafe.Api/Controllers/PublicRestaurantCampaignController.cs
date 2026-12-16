using ECafe.Api.Security;
using ECafe.Application.Routes;
using ECafe.Application.Services.RestaurantCampaigns;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicRestaurantCampaignController(IRestaurantCampaignService service) : BaseController
{
    [HttpGet(RestaurantCampaignRoutes.PublicCollection)]
    [EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
    public async Task<IActionResult> Page(int restaurantId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.PublicPageAsync(restaurantId, beforeId, token));

    [HttpGet(RestaurantCampaignRoutes.PublicImage)]
    [EnableRateLimiting(RateLimitPolicyNames.FileDownload)]
    public async Task<IActionResult> Image(int restaurantId, int campaignId, CancellationToken token)
    {
        var file = await service.ImageAsync(restaurantId, campaignId, true, token);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file.Bytes, file.ContentType);
    }
}
