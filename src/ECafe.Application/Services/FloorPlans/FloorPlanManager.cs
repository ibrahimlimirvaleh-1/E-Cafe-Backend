using System.Data;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.FloorPlans;
using ECafe.Application.Repositories;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Routes;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.FloorPlans;

public sealed partial class FloorPlanManager(IRestaurantRepository restaurants, ITableRepository tables,
    IBaseRepository<RestaurantFloorPlan> plans, IBaseRepository<FloorPlanImage> images,
    IBaseRepository<FloorPlanMarker> markers, IBaseRepository<FloorPlanOperation> operations,
    IBaseRepository<Domain.Entities.AuditLog> audit, IApplicationDbTransactionFactory transactions, IUserRefreshTokenRepository sessions,
    FloorPlanAccess access, IFloorPlanImageService imageProcessor, TimeProvider clock, RestaurantPackageAccess packageAccess)
{
    public async Task<FloorPlanPublicResponse> PublicAsync(int restaurantId, CancellationToken token)
    {
        await RequireEligibleRestaurantAsync(restaurantId, token);
        if (!await packageAccess.AllowsFloorPlanAsync(restaurantId, token))
            return new(restaurantId, null);
        var (_, _, picture) = await ReadContextAsync(restaurantId, manager: false, token);
        if (!await packageAccess.AllowsFloorPlanAsync(restaurantId, token))
            return new(restaurantId, null);
        return new(restaurantId, picture);
    }

    public async Task<FloorPlanContextResponse> ManagerAsync(int restaurantId, CancellationToken token)
    {
        await access.RequireManagerAsync(restaurantId, writing: false, token);
        await RequireEligibleRestaurantAsync(restaurantId, token);
        var (enabled, version, picture) = await ReadContextAsync(restaurantId, manager: true, token);
        await access.RequireManagerAsync(restaurantId, writing: false, token);
        return new(restaurantId, enabled, version, picture is not null,
            enabled && await packageAccess.AllowsFloorPlanAsync(restaurantId, token) && await access.CanEditAsync(token), picture);
    }

    public async Task<FloorPlanContextResponse> AdminAsync(int restaurantId, CancellationToken token)
    {
        await access.RequireAdminAsync(token);
        if (!await restaurants.Query(row => row.Id == restaurantId).AnyAsync(token))
            throw new NotFoundException(ErrorCode.RestaurantNotFound);
        var status = await plans.Query(row => row.RestaurantId == restaurantId)
            .Select(row => new { row.Enabled, row.Version, HasPlan = row.Image != null }).SingleOrDefaultAsync(token);
        return new(restaurantId, status?.Enabled ?? false, status?.Version ?? 0, status?.HasPlan ?? false, false, null);
    }

    public async Task<GetFileResponse> ImageAsync(int restaurantId, int version, bool manager, CancellationToken token)
    {
        if (version <= 0) throw new NotFoundException(ErrorCode.FloorPlanNotFound);
        if (manager) await access.RequireManagerAsync(restaurantId, writing: false, token);
        await RequireEligibleRestaurantAsync(restaurantId, token);
        if (!manager && !await packageAccess.AllowsFloorPlanAsync(restaurantId, token))
            throw new NotFoundException(ErrorCode.FloorPlanNotFound);
        var query = plans.Query(row => row.RestaurantId == restaurantId && row.Version == version && row.Image != null &&
            (manager || row.Enabled));
        var image = await query.Select(row => new { row.Image!.Raster, row.Image.ContentType }).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.FloorPlanNotFound);
        if (manager) await access.RequireManagerAsync(restaurantId, writing: false, token);
        await RequireEligibleRestaurantAsync(restaurantId, token);
        if (!manager && !await packageAccess.AllowsFloorPlanAsync(restaurantId, token))
            throw new NotFoundException(ErrorCode.FloorPlanNotFound);
        if (!await query.AnyAsync(token)) throw new NotFoundException(ErrorCode.FloorPlanNotFound);
        return new(image.Raster, image.ContentType, null);
    }

    /// <summary>Plan və nöqtələri eyni DB görünüşündən oxuyur, rasteri və köhnə public versiyanı qaytarmır.</summary>
    private async Task<(bool Enabled, int Version, FloorPlanPicture? Picture)> ReadContextAsync(int restaurantId, bool manager, CancellationToken token)
    {
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var row = await plans.Query(value => value.RestaurantId == restaurantId)
            .Select(value => new { value.Enabled, value.Version,
                Width = value.Image == null ? (int?)null : value.Image.Width,
                Height = value.Image == null ? (int?)null : value.Image.Height }).SingleOrDefaultAsync(token);
        FloorPlanPicture? picture = null;
        if (row is { Width: > 0, Height: > 0 } && (manager || row.Enabled))
        {
            var points = await (from point in markers.Query(point => point.RestaurantId == restaurantId)
                join table in tables.Query(table => table.RestaurantId == restaurantId && table.IsActive) on point.TableId equals table.Id
                orderby table.TableNo, table.Id
                select new FloorPlanPublicPoint(table.Id, table.TableNo, table.Capacity, point.X, point.Y))
                .ToArrayAsync(token);
            picture = new(FloorPlanRoutes.ImagePath(manager, restaurantId, row.Version), row.Width!.Value, row.Height!.Value, points);
        }
        await transaction.CommitAsync(token);
        if (picture is not null && !await plans.Query(value => value.RestaurantId == restaurantId &&
            value.Version == row!.Version && (manager || value.Enabled)).AnyAsync(token))
            throw new NotFoundException(ErrorCode.FloorPlanNotFound);
        if (!manager) await RequireEligibleRestaurantAsync(restaurantId, token);
        return (row?.Enabled ?? false, row?.Version ?? 0, picture);
    }

    /// <summary>Rezervasiya və ictimai profil üçün aktiv restoran sərhədini təkrar istifadə edir.</summary>
    private async Task RequireEligibleRestaurantAsync(int restaurantId, CancellationToken token)
    {
        if (restaurantId <= 0 || !await restaurants.GetActiveRestaurants().AnyAsync(row => row.Id == restaurantId, token))
            throw new NotFoundException(ErrorCode.FloorPlanNotFound);
    }
}
