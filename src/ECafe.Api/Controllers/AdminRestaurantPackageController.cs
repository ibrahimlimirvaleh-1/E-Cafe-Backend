using ECafe.Application.DTOs.Packages;
using ECafe.Application.Routes;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.SuperAdmin)]
[HasPermission(PermissionCode.ManageRestaurantContracts)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminRestaurantPackageController(RestaurantPackageCatalog catalog) : BaseController
{
    [HttpGet(PackageRoutes.Admin)]
    public Task<AdminPackageResponse[]> List(CancellationToken token)
        => catalog.AdminListAsync(token);

    [HttpGet(PackageRoutes.Detail)]
    public Task<AdminPackageResponse> Detail(int id, CancellationToken token)
        => catalog.AdminDetailAsync(id, token);

    [HttpPost(PackageRoutes.Admin)]
    public Task<AdminPackageResponse> Create([FromBody] CreatePackageRequest request, CancellationToken token)
        => catalog.CreateAsync(request, token);

    [HttpPut(PackageRoutes.Metadata)]
    public Task<AdminPackageResponse> Metadata(int id, [FromBody] UpdatePackageMetadataRequest request, CancellationToken token)
        => catalog.UpdateMetadataAsync(id, request, token);

    [HttpPut(PackageRoutes.Draft)]
    public Task<AdminPackageResponse> Draft(int id, [FromBody] UpdatePackageDraftRequest request, CancellationToken token)
        => catalog.UpdateDraftAsync(id, request, token);

    [HttpPost(PackageRoutes.Publish)]
    public Task<AdminPackageResponse> Publish(int id, [FromBody] ChangePackageStateRequest request, CancellationToken token)
        => catalog.PublishAsync(id, request.ExpectedRevision, token);

    [HttpPost(PackageRoutes.Archive)]
    public Task<AdminPackageResponse> Archive(int id, [FromBody] ChangePackageStateRequest request, CancellationToken token)
        => catalog.ArchiveAsync(id, request.ExpectedRevision, token);
}
