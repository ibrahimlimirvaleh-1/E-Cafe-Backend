using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.ProductAnnouncements;

public sealed partial class ProductAnnouncementManager
{
    public async Task<AnnouncementCapabilities> CapabilitiesAsync(CancellationToken cancellationToken)
    {
        await RequireAdminAsync(cancellationToken);
        return new(ProductAnnouncementPolicy.AudienceRoleIds, AnnouncementInternalPath.MaximumLength,
            ProductAnnouncementPolicy.MaximumTitleLength, ProductAnnouncementPolicy.MaximumBodyLength,
            ProductAnnouncementPolicy.MaximumTitleLength, await media.PolicyAsync(cancellationToken));
    }

    public async Task<AnnouncementRestaurantPage> RestaurantsAsync(string? search, int? afterId, CancellationToken cancellationToken)
    {
        await RequireAdminAsync(cancellationToken);
        if (afterId is <= 0 || search?.Length > ProductAnnouncementPolicy.MaximumTitleLength) throw Invalid();
        search = search?.Trim();
        var query = restaurants.Query(row => row.IsActive && (!afterId.HasValue || row.Id > afterId.Value));
        if (!string.IsNullOrEmpty(search)) query = query.Where(row => row.Name.Contains(search));
        var rows = await query.OrderBy(row => row.Id).Select(row => new AnnouncementRestaurantOption(row.Id, row.Name))
            .Take(ProductAnnouncementPolicy.AdminPageSize + 1).ToListAsync(cancellationToken);
        var more = rows.Count > ProductAnnouncementPolicy.AdminPageSize;
        var items = rows.Take(ProductAnnouncementPolicy.AdminPageSize).ToArray();
        return new(items, more, more ? items[^1].Id : null);
    }

    public async Task<AnnouncementRestaurantOption> RestaurantAsync(int restaurantId, CancellationToken cancellationToken)
    {
        await RequireAdminAsync(cancellationToken);
        if (restaurantId <= 0) throw Invalid();
        return await restaurants.Query(row => row.Id == restaurantId && row.IsActive)
            .Select(row => new AnnouncementRestaurantOption(row.Id, row.Name)).SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCode.AnnouncementNotFound);
    }

    /// <summary>Yeni elan hədəfini aktiv restorana bağlayır; müştəridən həmin restoranla əlaqə tələb etmir.</summary>
    private async Task ValidateRestaurantAsync(int? restaurantId, CancellationToken cancellationToken)
    {
        if (restaurantId.HasValue && !await restaurants.Query(row => row.Id == restaurantId.Value && row.IsActive).AnyAsync(cancellationToken))
            throw Invalid();
    }

    /// <summary>Oxuma və təsdiq eyni canlı profil sərhədindən istifadə edir; köhnə keçid icazələri dəyişmir.</summary>
    private async Task<bool> CanReadTargetAsync(ProductAnnouncement row, AnnouncementAudience audience, CancellationToken cancellationToken)
    {
        if (row.Destination != ProductAnnouncementPolicy.InternalLink) return audience.Destinations.Contains(row.Destination);
        if (!AnnouncementInternalPath.IsValid(row.TargetPath)) return false;
        if (!row.RestaurantId.HasValue) return true;
        if (audience.RoleId is not ((int)RoleCode.Customer) and not ((int)RoleCode.SuperAdmin) && row.RestaurantId != audience.RestaurantId)
            return false;
        return await restaurants.Query(value => value.Id == row.RestaurantId.Value && value.IsActive).AnyAsync(cancellationToken);
    }
}
