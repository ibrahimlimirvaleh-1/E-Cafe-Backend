using ECafe.Api.Security;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Routes;
using ECafe.Application.Services.TablePanoramas;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.SuperAdmin)]
[HasPermission(PermissionCode.ManageTablePanoramas)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class AdminTablePanoramaController(ITablePanoramaService service) : BaseController
{
    [HttpGet(TablePanoramaRoutes.Admin)]
    public async Task<IActionResult> Context(int restaurantId, CancellationToken token)
        => Ok(await service.ContextAsync(restaurantId, false, token));

    [HttpGet(TablePanoramaRoutes.Operation)]
    public async Task<IActionResult> Operation(int restaurantId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(restaurantId, requestId, token));

    [HttpPut(TablePanoramaRoutes.Setting)]
    [EnableRateLimiting(RateLimitPolicyNames.FileUpload)]
    public async Task<IActionResult> Setting(int restaurantId, [FromBody] TablePanoramaSettingRequest body, CancellationToken token)
        => Ok(await service.SettingAsync(restaurantId, body, token));

    [HttpPut(TablePanoramaRoutes.Table)]
    [EnableRateLimiting(RateLimitPolicyNames.FileUpload)]
    public async Task<IActionResult> Save(int restaurantId, int tableId, [FromBody] TablePanoramaSaveRequest body, CancellationToken token)
        => Ok(await service.SaveAsync(restaurantId, tableId, body, token));

    [HttpDelete(TablePanoramaRoutes.Table)]
    [EnableRateLimiting(RateLimitPolicyNames.FileUpload)]
    public async Task<IActionResult> Delete(int restaurantId, int tableId, [FromBody] TablePanoramaDeleteRequest body, CancellationToken token)
        => Ok(await service.DeleteAsync(restaurantId, tableId, body, token));

    [HttpGet(TablePanoramaRoutes.AdminImage)]
    [EnableRateLimiting(RateLimitPolicyNames.FileDownload)]
    public async Task<IActionResult> Image(int restaurantId, int tableId, int version, CancellationToken token)
    {
        var image = await service.ImageAsync(restaurantId, tableId, version, "admin", token);
        Response.Headers.CacheControl = "no-store, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Bytes, image.ContentType);
    }
}
