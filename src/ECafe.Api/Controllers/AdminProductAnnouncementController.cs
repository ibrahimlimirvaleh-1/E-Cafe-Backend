using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using ECafe.Api.Security;
using System.Net.Mime;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Application.Services.ProductAnnouncements;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.SuperAdmin)]
[HasPermission(PermissionCode.ManageProductAnnouncements)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.ProductAnnouncements)]
[RequestSizeLimit(16 * 1024)]
public sealed class AdminProductAnnouncementController(IProductAnnouncementService service) : BaseController
{
    [HttpGet(ApiRoutes.ProductAnnouncements.AdminImage)]
    [BufferedFileDownload]
    public async Task<IActionResult> Image([FromRoute] int id, [FromQuery] int version, CancellationToken cancellationToken)
    {
        var image = await service.ImageAsync(id, version, true, cancellationToken);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet(ApiRoutes.ProductAnnouncements.AdminList)]
    public async Task<IActionResult> List([FromQuery] int? beforeId, CancellationToken cancellationToken)
        => Ok(await service.AdminPageAsync(beforeId, cancellationToken));

    [HttpGet(ApiRoutes.ProductAnnouncements.Destinations)]
    public async Task<IActionResult> Destinations(CancellationToken cancellationToken)
        => Ok((await service.DestinationsAsync(cancellationToken)).Select(value => new { value.Key, value.RoleIds }));

    [HttpGet(ApiRoutes.ProductAnnouncements.Capabilities)]
    public async Task<IActionResult> Capabilities(CancellationToken cancellationToken)
        => Ok(await service.CapabilitiesAsync(cancellationToken));

    [HttpGet(ApiRoutes.ProductAnnouncements.Restaurants)]
    public async Task<IActionResult> Restaurants([FromQuery] string? search, [FromQuery] int? afterId, CancellationToken cancellationToken)
        => Ok(await service.RestaurantsAsync(search, afterId, cancellationToken));

    [HttpGet(ApiRoutes.ProductAnnouncements.Restaurant)]
    public async Task<IActionResult> Restaurant([FromRoute] int restaurantId, CancellationToken cancellationToken)
        => Ok(await service.RestaurantAsync(restaurantId, cancellationToken));

    [HttpPost(ApiRoutes.ProductAnnouncements.AdminList)]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> Create([FromBody] AnnouncementWriteRequest request, CancellationToken cancellationToken)
        => Ok(await service.CreateAsync(request, cancellationToken));

    [HttpPut(ApiRoutes.ProductAnnouncements.AdminItem)]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> Update([FromRoute] int id, [FromBody] AnnouncementWriteRequest request, CancellationToken cancellationToken)
        => Ok(await service.UpdateAsync(id, request, cancellationToken));

    [HttpPost(ApiRoutes.ProductAnnouncements.Publish)]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> Publish([FromRoute] int id, [FromBody] AnnouncementVersionRequest request, CancellationToken cancellationToken)
        => Ok(await service.SetPublishedAsync(id, request, true, cancellationToken));

    [HttpPost(ApiRoutes.ProductAnnouncements.Unpublish)]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> Unpublish([FromRoute] int id, [FromBody] AnnouncementVersionRequest request, CancellationToken cancellationToken)
        => Ok(await service.SetPublishedAsync(id, request, false, cancellationToken));
}
