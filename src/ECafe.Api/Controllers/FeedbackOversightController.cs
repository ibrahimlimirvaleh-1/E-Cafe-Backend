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
public sealed class FeedbackOversightController(ICustomerFeedbackService service) : BaseController
{
    [HttpGet(FeedbackRoutes.Oversight + FeedbackRoutes.Capabilities)]
    public async Task<IActionResult> Capabilities(CancellationToken token, [FromQuery] int? restaurantId = null)
        => Ok(await service.CapabilitiesAsync(new("oversight", restaurantId), token));

    [HttpGet(FeedbackRoutes.Oversight)]
    public async Task<IActionResult> List(CancellationToken token, [FromQuery] string? status = null,
        [FromQuery] bool unreadOnly = false, [FromQuery] string? cursor = null, [FromQuery] int? restaurantId = null)
        => Ok(await service.ListAsync(new("oversight", restaurantId), status, unreadOnly, cursor, token));

    [HttpGet(FeedbackRoutes.Oversight + FeedbackRoutes.Detail)]
    public async Task<IActionResult> Detail(int id, CancellationToken token, [FromQuery] int? restaurantId = null)
        => Ok(await service.GetAsync(new("oversight", restaurantId), id, token));

    [HttpGet(FeedbackRoutes.Oversight + FeedbackRoutes.Entries)]
    public async Task<IActionResult> Entries(int id, CancellationToken token, [FromQuery] int afterSequence = 0, [FromQuery] int? restaurantId = null)
        => Ok(await service.EntriesAsync(new("oversight", restaurantId), id, afterSequence, token));

    [HttpGet(FeedbackRoutes.Oversight + FeedbackRoutes.Image)]
    public async Task<IActionResult> Image(int id, int entryId, CancellationToken token, [FromQuery] int? restaurantId = null)
    {
        var image = await service.ImageAsync(new("oversight", restaurantId), id, entryId, token);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }
}
