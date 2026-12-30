using ECafe.Api.Security;
using ECafe.Application.DTOs.Packages;
using ECafe.Application.Routes;
using ECafe.Application.Services.Packages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicyNames.PublicRead)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PublicRestaurantPackageController(RestaurantPackageCatalog catalog) : BaseController
{
    [HttpGet(PackageRoutes.Public)]
    public Task<PublicPackageResponse[]> List(CancellationToken token)
        => catalog.PublicListAsync(token);
}
