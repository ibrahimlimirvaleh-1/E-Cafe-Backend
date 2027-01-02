using ECafe.Api.Security;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Routes;
using ECafe.Application.Services.Feedback;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.Customer)]
[TypeFilter(typeof(FeedbackRequestSizeFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(CustomerFeedbackPolicy.MaximumRequestBytes)]
[EnableRateLimiting(RateLimitPolicyNames.FeedbackRead)]
public sealed class CustomerFeedbackController(ICustomerFeedbackService service) : BaseController
{
    [HttpGet(FeedbackRoutes.CustomerCapabilities)]
    public async Task<IActionResult> Capabilities(CancellationToken token)
        => Ok(await service.CapabilitiesAsync(new("customer"), token));

    [HttpGet(FeedbackRoutes.Customer)]
    public async Task<IActionResult> List(CancellationToken token, [FromQuery] string? status = null,
        [FromQuery] bool unreadOnly = false, [FromQuery] string? cursor = null)
        => Ok(await service.ListAsync(new("customer"), status, unreadOnly, cursor, token));

    [HttpGet(FeedbackRoutes.CustomerDetail)]
    public async Task<IActionResult> Detail(int id, CancellationToken token)
        => Ok(await service.GetAsync(new("customer"), id, token));

    [HttpGet(FeedbackRoutes.CustomerEntries)]
    public async Task<IActionResult> Entries(int id, CancellationToken token, [FromQuery] int afterSequence = 0)
        => Ok(await service.EntriesAsync(new("customer"), id, afterSequence, token));

    [HttpGet(FeedbackRoutes.CustomerImage)]
    [BufferedFileDownload]
    public async Task<IActionResult> Image(int id, int entryId, CancellationToken token)
    {
        var image = await service.ImageAsync(new("customer"), id, entryId, token);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet(FeedbackRoutes.CustomerOperation)]
    public async Task<IActionResult> Operation(Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(new("customer"), requestId, token));

    [HttpPost(FeedbackRoutes.CustomerMessages)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Message(int id, [FromBody] FeedbackMessageRequest body, CancellationToken token)
        => Ok(await service.MessageAsync(new("customer"), id, body, token));

    [HttpPost(FeedbackRoutes.CustomerRead)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Read(int id, [FromBody] FeedbackReadRequest body, CancellationToken token)
    {
        await service.MarkReadAsync(new("customer"), id, body, token);
        return NoContent();
    }

    [HttpPost(FeedbackRoutes.Customer)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Create([FromBody] FeedbackCreateRequest body, CancellationToken token)
        => Ok(await service.CreateAsync(body, token));

    [HttpPost(FeedbackRoutes.CustomerReopen)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Reopen(int id, [FromBody] FeedbackDecisionRequest body, CancellationToken token)
        => Ok(await service.ReopenAsync(id, body, token));

    [HttpGet(FeedbackRoutes.Restaurants)]
    public async Task<IActionResult> Restaurants(CancellationToken token, [FromQuery] string? search = null, [FromQuery] int? afterId = null)
        => Ok(await service.RestaurantsAsync(search, afterId, token));

    [HttpGet(FeedbackRoutes.Records)]
    public async Task<IActionResult> Records([FromQuery] string kind, CancellationToken token,
        [FromQuery] int? restaurantId = null, [FromQuery] int? beforeId = null)
        => Ok(await service.RecordsAsync(kind, restaurantId, beforeId, token));
}
