using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using ECafe.Api.Security;
using ECafe.Application.DTOs.SiteAppearance;
using ECafe.Application.Routes;
using ECafe.Application.Services.SiteAppearance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
public sealed class SiteAppearanceController(ISiteHolidayService service) : BaseController
{
    [RequireRole(RoleCode.SuperAdmin)]
    [HasPermission(PermissionCode.ManageSiteAppearance)]
    [HttpGet(SiteAppearanceRoutes.Holiday)]
    public async Task<IActionResult> Get(CancellationToken token) => Ok(await service.GetAdminAsync(token));

    [RequireRole(RoleCode.SuperAdmin)]
    [HasPermission(PermissionCode.ManageSiteAppearance)]
    [HttpPut(SiteAppearanceRoutes.Holiday)]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Save([FromBody] SiteHolidayWriteRequest body, CancellationToken token)
        => Ok(await service.SaveAsync(body, token));

    [AllowAnonymous]
    [HttpGet(SiteAppearanceRoutes.PublicHoliday)]
    public async Task<IActionResult> Public(CancellationToken token) => Ok(await service.GetPublicAsync(token));
}
