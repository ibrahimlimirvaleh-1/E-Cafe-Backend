using ECafe.Api.Security;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Routes;
using ECafe.Application.Services.RestaurantCampaigns;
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
public sealed class RestaurantCampaignController(IRestaurantCampaignService service) : BaseController
{
    [HttpGet(RestaurantCampaignRoutes.Collection)]
    public async Task<IActionResult> Page(int restaurantId, [FromQuery] int? beforeId, CancellationToken token)
        => Ok(await service.PageAsync(restaurantId, beforeId, token));

    [HttpGet(RestaurantCampaignRoutes.Detail)]
    public async Task<IActionResult> Get(int restaurantId, int campaignId, CancellationToken token)
        => Ok(await service.GetAsync(restaurantId, campaignId, token));

    [HttpGet(RestaurantCampaignRoutes.ByRequest)]
    public async Task<IActionResult> ByRequest(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, token));

    [HttpPost(RestaurantCampaignRoutes.Collection)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Create(int restaurantId, [FromBody] CampaignCreateRequest body, CancellationToken token)
        => Ok(await service.CreateAsync(restaurantId, body, token));

    [HttpPut(RestaurantCampaignRoutes.Detail)]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Update(int restaurantId, int campaignId, [FromBody] CampaignUpdateRequest body, CancellationToken token)
        => Ok(await service.UpdateAsync(restaurantId, campaignId, body, token));

    [HttpPost(RestaurantCampaignRoutes.Publish)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Publish(int restaurantId, int campaignId, [FromBody] CampaignVersionRequest body, CancellationToken token)
        => Ok(await service.SetPublishedAsync(restaurantId, campaignId, body, true, token));

    [HttpPost(RestaurantCampaignRoutes.Unpublish)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Unpublish(int restaurantId, int campaignId, [FromBody] CampaignVersionRequest body, CancellationToken token)
        => Ok(await service.SetPublishedAsync(restaurantId, campaignId, body, false, token));

    [HttpGet(RestaurantCampaignRoutes.Image)]
    [EnableRateLimiting(RateLimitPolicyNames.FileDownload)]
    public async Task<IActionResult> Image(int restaurantId, int campaignId, CancellationToken token)
    {
        var file = await service.ImageAsync(restaurantId, campaignId, false, token);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file.Bytes, file.ContentType);
    }
}
