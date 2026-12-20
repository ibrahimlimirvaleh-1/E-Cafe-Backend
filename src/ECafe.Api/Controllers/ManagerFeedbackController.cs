using ECafe.Api.Security;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Routes;
using ECafe.Application.Services.Feedback;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[Authorize]
[TypeFilter(typeof(FeedbackRequestSizeFilter))]
[HasPermission(PermissionCode.ManageCustomerFeedback)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(CustomerFeedbackPolicy.MaximumRequestBytes)]
[EnableRateLimiting(RateLimitPolicyNames.FeedbackRead)]
public sealed class ManagerFeedbackController(ICustomerFeedbackService service) : BaseController
{
    [HttpGet(FeedbackRoutes.Manager + FeedbackRoutes.Capabilities)]
    public async Task<IActionResult> Capabilities(int restaurantId, CancellationToken token)
        => Ok(await service.CapabilitiesAsync(new("manager", restaurantId), token));

    [HttpGet(FeedbackRoutes.Manager)]
    public async Task<IActionResult> List(int restaurantId, CancellationToken token, [FromQuery] string? status = null,
        [FromQuery] bool unreadOnly = false, [FromQuery] string? cursor = null)
        => Ok(await service.ListAsync(new("manager", restaurantId), status, unreadOnly, cursor, token));

    [HttpGet(FeedbackRoutes.Manager + FeedbackRoutes.Detail)]
    public async Task<IActionResult> Detail(int restaurantId, int id, CancellationToken token)
        => Ok(await service.GetAsync(new("manager", restaurantId), id, token));

    [HttpGet(FeedbackRoutes.Manager + FeedbackRoutes.Entries)]
    public async Task<IActionResult> Entries(int restaurantId, int id, CancellationToken token, [FromQuery] int afterSequence = 0)
        => Ok(await service.EntriesAsync(new("manager", restaurantId), id, afterSequence, token));

    [HttpGet(FeedbackRoutes.Manager + FeedbackRoutes.Image)]
    public async Task<IActionResult> Image(int restaurantId, int id, int entryId, CancellationToken token)
    {
        var image = await service.ImageAsync(new("manager", restaurantId), id, entryId, token);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet(FeedbackRoutes.Manager + FeedbackRoutes.Operation)]
    public async Task<IActionResult> Operation(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(new("manager", restaurantId), requestId, token));

    [HttpPost(FeedbackRoutes.Manager + FeedbackRoutes.Messages)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Message(int restaurantId, int id, [FromBody] FeedbackMessageRequest body, CancellationToken token)
        => Ok(await service.MessageAsync(new("manager", restaurantId), id, body, token));

    [HttpPost(FeedbackRoutes.Manager + FeedbackRoutes.Read)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Read(int restaurantId, int id, [FromBody] FeedbackReadRequest body, CancellationToken token)
    {
        await service.MarkReadAsync(new("manager", restaurantId), id, body, token);
        return NoContent();
    }

    [HttpPost(FeedbackRoutes.Manager + FeedbackRoutes.Resolve)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Resolve(int restaurantId, int id, [FromBody] FeedbackDecisionRequest body, CancellationToken token)
        => Ok(await service.ResolveAsync(new("manager", restaurantId), id, body, token));
}
