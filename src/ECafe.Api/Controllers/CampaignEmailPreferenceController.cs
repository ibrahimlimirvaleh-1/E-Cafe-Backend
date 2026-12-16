using ECafe.Api.Security;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Routes;
using ECafe.Infrastructure.Services.Campaigns;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class CampaignEmailPreferenceController(CampaignEmailPreferences service) : BaseController
{
    [Authorize]
    [HttpGet(RestaurantCampaignRoutes.EmailPreference)]
    public async Task<IActionResult> Get(CancellationToken token) => Ok(await service.GetAsync(token));

    [Authorize]
    [HttpPut(RestaurantCampaignRoutes.EmailPreference)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Put([FromBody] CampaignEmailPreferenceRequest body, CancellationToken token)
        => Ok(await service.SetAsync(body, token));

    [AllowAnonymous]
    [HttpPost(RestaurantCampaignRoutes.EmailUnsubscribe)]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Unsubscribe([FromBody] CampaignEmailUnsubscribeRequest body, CancellationToken token)
    {
        await service.UnsubscribeAsync(body?.Token, token);
        return NoContent();
    }
}
