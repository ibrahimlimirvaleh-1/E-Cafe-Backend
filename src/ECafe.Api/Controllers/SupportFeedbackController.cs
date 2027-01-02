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

[RequireRole(RoleCode.SuperAdmin)]
[TypeFilter(typeof(FeedbackRequestSizeFilter))]
[HasPermission(PermissionCode.ManagePlatformFeedback)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(CustomerFeedbackPolicy.MaximumRequestBytes)]
[EnableRateLimiting(RateLimitPolicyNames.FeedbackRead)]
public sealed class SupportFeedbackController(ICustomerFeedbackService service) : BaseController
{
    [HttpGet(FeedbackRoutes.SupportCapabilities)]
    public async Task<IActionResult> Capabilities(CancellationToken token)
        => Ok(await service.CapabilitiesAsync(new("support"), token));

    [HttpGet(FeedbackRoutes.Support)]
    public async Task<IActionResult> List(CancellationToken token, [FromQuery] string? status = null,
        [FromQuery] bool unreadOnly = false, [FromQuery] string? cursor = null)
        => Ok(await service.ListAsync(new("support"), status, unreadOnly, cursor, token));

    [HttpGet(FeedbackRoutes.SupportDetail)]
    public async Task<IActionResult> Detail(int id, CancellationToken token)
        => Ok(await service.GetAsync(new("support"), id, token));

    [HttpGet(FeedbackRoutes.SupportEntries)]
    public async Task<IActionResult> Entries(int id, CancellationToken token, [FromQuery] int afterSequence = 0)
        => Ok(await service.EntriesAsync(new("support"), id, afterSequence, token));

    [HttpGet(FeedbackRoutes.SupportImage)]
    [BufferedFileDownload]
    public async Task<IActionResult> Image(int id, int entryId, CancellationToken token)
    {
        var image = await service.ImageAsync(new("support"), id, entryId, token);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet(FeedbackRoutes.SupportOperation)]
    public async Task<IActionResult> Operation(Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(new("support"), requestId, token));

    [HttpPost(FeedbackRoutes.SupportMessages)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Message(int id, [FromBody] FeedbackMessageRequest body, CancellationToken token)
        => Ok(await service.MessageAsync(new("support"), id, body, token));

    [HttpPost(FeedbackRoutes.SupportRead)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Read(int id, [FromBody] FeedbackReadRequest body, CancellationToken token)
    {
        await service.MarkReadAsync(new("support"), id, body, token);
        return NoContent();
    }

    [HttpPost(FeedbackRoutes.SupportResolve)]
    [EnableRateLimiting(RateLimitPolicyNames.FeedbackWrite)]
    public async Task<IActionResult> Resolve(int id, [FromBody] FeedbackDecisionRequest body, CancellationToken token)
        => Ok(await service.ResolveAsync(new("support"), id, body, token));
}
