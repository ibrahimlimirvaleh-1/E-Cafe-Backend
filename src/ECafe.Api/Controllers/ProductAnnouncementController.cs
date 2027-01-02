using ECafe.Api.Security;
using System.Net.Mime;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Application.Services.ProductAnnouncements;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.ProductAnnouncements)]
public sealed class ProductAnnouncementController(IProductAnnouncementService service) : BaseController
{
    [HttpGet(ApiRoutes.ProductAnnouncements.Image)]
    [BufferedFileDownload]
    public async Task<IActionResult> Image([FromRoute] int id, [FromQuery] int version, CancellationToken cancellationToken)
    {
        var image = await service.ImageAsync(id, version, false, cancellationToken);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet(ApiRoutes.ProductAnnouncements.Pending)]
    public async Task<IActionResult> Pending(CancellationToken cancellationToken)
        => Ok(await service.PendingAsync(cancellationToken));

    [HttpPost(ApiRoutes.ProductAnnouncements.Acknowledge)]
    [Consumes(MediaTypeNames.Application.Json)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Acknowledge([FromRoute] int id, [FromBody] AnnouncementAcknowledgeRequest request, CancellationToken cancellationToken)
    {
        await service.AcknowledgeAsync(id, request, cancellationToken);
        return NoContent();
    }
}
