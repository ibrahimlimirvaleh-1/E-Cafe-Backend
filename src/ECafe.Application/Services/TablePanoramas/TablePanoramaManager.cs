using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Repositories;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Routes;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.TablePanoramas;

public sealed partial class TablePanoramaManager(IRestaurantRepository restaurants, ITableRepository tables,
    IBaseRepository<TablePanorama> panoramas, IBaseRepository<TablePanoramaOperation> operations,
    IBaseRepository<Domain.Entities.AuditLog> audit, IApplicationDbTransactionFactory transactions,
    IUserRefreshTokenRepository sessions, ITablePanoramaAccess access, TablePanoramaMedia media, TimeProvider clock,
    RestaurantPackageAccess packageAccess) : ITablePanoramaService
{
    public async Task<TablePanoramaContextResponse> ContextAsync(int restaurantId, bool manager, CancellationToken token)
    {
        var audience = manager ? "manager" : "admin";
        await RequireReadAsync(restaurantId, audience, token);
        var restaurant = await restaurants.Query(row => row.Id == restaurantId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        var rows = await tables.Query(row => row.RestaurantId == restaurantId).OrderBy(row => row.TableNo).ThenBy(row => row.Id)
            .Select(row => new { row.Id, row.TableNo, row.Name, row.IsActive }).ToListAsync(token);
        var stored = await panoramas.Query(row => row.Table.RestaurantId == restaurantId)
            .Select(row => new { row.TableId, row.Version, row.FileId, row.Width, row.Height,
                Valid = row.File != null && !row.File.IsDeleted && row.File.FileTypeId == 9 && !row.File.FileType.IsPublic }).ToListAsync(token);
        var map = stored.ToDictionary(row => row.TableId);
        var result = rows.Select(row =>
        {
            var value = map.GetValueOrDefault(row.Id);
            var has = value is { FileId: not null, Width: > 0, Height: > 0, Valid: true };
            return new TablePanoramaTableResponse(row.Id, row.TableNo, row.Name, row.IsActive, value?.Version ?? 0, has,
                has ? TablePanoramaRoutes.ImagePath(audience, restaurantId, row.Id, value!.Version) : null,
                has ? value!.Width : null, has ? value!.Height : null);
        }).ToArray();
        var policy = manager ? null : await media.PolicyAsync(token);
        await RequireReadAsync(restaurantId, audience, token);
        return new(restaurant.Id, restaurant.Name, restaurant.TablePanoramaEnabled, restaurant.TablePanoramaVersion, !manager, policy, result);
    }

    public async Task<TablePanoramaPublicResponse> PublicAsync(int restaurantId, CancellationToken token)
    {
        await RequireReadAsync(restaurantId, "public", token);
        var items = await PublicPackageMetadataReader.ReadAsync(
            ct => packageAccess.AllowsPanoramaAsync(restaurantId, ct),
            ct => ReadAvailablePublicItemsAsync(restaurantId, ct),
            token,
            validateAfterRead: ct => RequireReadAsync(restaurantId, "public", ct));
        return new(restaurantId, items?.Select(row => row with
            { ImageUrl = TablePanoramaRoutes.ImagePath("public", restaurantId, row.TableId, row.Version) }).ToArray() ?? []);
    }

    /// <summary>İctimai 360 məlumatını oxuyur və filial ayarı arada söndürülübsə seçilmiş məlumatı qaytarmır.</summary>
    private async Task<List<TablePanoramaPublicItem>?> ReadAvailablePublicItemsAsync(int restaurantId, CancellationToken token)
    {
        var items = await PublicRows(restaurantId).Select(row => new TablePanoramaPublicItem(row.TableId, row.Version,
            "", row.Width!.Value, row.Height!.Value)).ToListAsync(token);
        return items.Count > 0 && await restaurants.Query(row => row.Id == restaurantId && row.TablePanoramaEnabled).AnyAsync(token)
            ? items : null;
    }

    public async Task<GetFileResponse> ImageAsync(int restaurantId, int tableId, int version, string audience, CancellationToken token)
    {
        await RequireReadAsync(restaurantId, audience, token);
        var fileId = await ImageFileAsync(restaurantId, tableId, version, audience, token);
        var result = await media.ReadAsync(fileId, token);
        await RequireReadAsync(restaurantId, audience, token);
        if (await ImageFileAsync(restaurantId, tableId, version, audience, token) != fileId)
            throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        return result;
    }

    /// <summary>Public yalnız aktiv müqaviləli restoranın aktiv masası və cari private panoramasını seçir.</summary>
    private IQueryable<TablePanorama> PublicRows(int restaurantId)
        => panoramas.Query(row => row.Table.RestaurantId == restaurantId && row.Table.IsActive &&
            row.Table.Restaurant.TablePanoramaEnabled && row.FileId != null && row.Width > 0 && row.Height > 0 &&
            row.File != null && !row.File.IsDeleted && row.File.FileTypeId == 9 && !row.File.FileType.IsPublic);

    /// <summary>Flag, versiya və masa aidiyyətini media oxumasından əvvəl və sonra eyni qayda ilə yoxlayır.</summary>
    private async Task<int> ImageFileAsync(int restaurantId, int tableId, int version, string audience, CancellationToken token)
    {
        if (tableId <= 0 || version <= 0) throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        if (audience == "public" && !await packageAccess.AllowsPanoramaAsync(restaurantId, token))
            throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        var query = audience == "public" ? PublicRows(restaurantId) :
            panoramas.Query(row => row.Table.RestaurantId == restaurantId && row.FileId != null &&
                row.File != null && !row.File.IsDeleted && row.File.FileTypeId == 9 && !row.File.FileType.IsPublic);
        return await query.Where(row => row.TableId == tableId && row.Version == version)
            .Select(row => row.FileId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
    }

    /// <summary>Admin, öz restoranının canlı meneceri və public eligible oxumasını ayırır; naməlum auditoriyanı rədd edir.</summary>
    private async Task RequireReadAsync(int restaurantId, string audience, CancellationToken token)
    {
        if (restaurantId <= 0) throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        switch (audience)
        {
            case "admin": await access.RequireAdminAsync(token); return;
            case "manager":
                await access.RequireManagerAsync(restaurantId, token);
                break;
            case "public": break;
            default: throw new ForbiddenException(ErrorCode.AccessDenied);
        }
        if (!await restaurants.GetActiveRestaurants().Where(row => row.Id == restaurantId).AnyAsync(token))
            throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
    }
}
