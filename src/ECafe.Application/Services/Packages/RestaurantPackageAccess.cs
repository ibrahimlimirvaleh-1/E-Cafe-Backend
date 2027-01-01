using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.RestaurantContract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using ContractEntity = ECafe.Domain.Entities.RestaurantContract;

namespace ECafe.Application.Services.Packages;

public sealed class RestaurantPackageAccess(IRestaurantContractRepository contracts, IRestaurantRepository restaurants, TimeProvider clock)
{
    /// <summary>Sifariş və müqavilə keçidini eyni restoran kilidində sıralayır.</summary>
    public Task LockRestaurantAsync(int restaurantId, CancellationToken token)
        => restaurants.AcquireScheduleLockAsync(restaurantId, token);

    /// <summary>Yalnız yeni xidmət yazılarını kəsir; əvvəlki əməliyyatın oxunuşuna və bağlanmasına toxunmur.</summary>
    public Task RequireOrdersAsync(int restaurantId, CancellationToken token)
        => ResolveWaiterPreparationAsync(restaurantId, token);

    /// <summary>Yeni masa və sifariş girişləri üçün qüvvədə olan paket hüququnu qaytarır.</summary>
    public Task<bool> AllowsNewOrdersAsync(int restaurantId, CancellationToken token)
        => RestaurantsAllowingNewOrders().AnyAsync(id => id == restaurantId, token);

    /// <summary>Sessiya oxunuşuna qoşula bilən, paketsiz müqavilələri də qoruyan sifariş hüququ sorğusudur.</summary>
    public IQueryable<int> RestaurantsAllowingNewOrders()
        => ActiveContracts().Where(value => value.PackageVersionId == null ||
            (value.PackageVersion!.Modules & PackageModule.Orders) == PackageModule.Orders)
            .Select(value => value.RestaurantId);

    /// <summary>Yeni sifariş yaradılarkən aktiv paketi yoxlayır və onun dəyişməz hazırlıq yolunu seçir.</summary>
    public async Task<bool> ResolveWaiterPreparationAsync(int restaurantId, CancellationToken token)
    {
        var active = await Active(restaurantId).Select(value => new
            { value.PackageVersionId, Modules = value.PackageVersion == null ? PackageModule.None : value.PackageVersion.Modules })
            .SingleOrDefaultAsync(token);
        if (active is null)
            throw new BusinessRuleException(ErrorCode.RestaurantActiveContractRequired);
        if (active.PackageVersionId.HasValue && !active.Modules.HasFlag(PackageModule.Orders))
            throw new BusinessRuleException(ErrorCode.PackageModuleUnavailable);
        return active.PackageVersionId.HasValue && !active.Modules.HasFlag(PackageModule.Kitchen);
    }

    /// <summary>Mövcud paketsiz müqavilələrdə filial ayarını saxlayır, paketli müqavilədə ayrıca əlavəni tələb edir.</summary>
    public Task<bool> AllowsFloorPlanAsync(int restaurantId, CancellationToken token)
        => Active(restaurantId).AnyAsync(value => value.PackageVersionId == null || value.FloorPlanIncluded, token);

    /// <summary>Paket əlavəsi 360°-ni təkbaşına aktiv etmir; mövcud admin flag-i də lazımdır.</summary>
    public Task<bool> AllowsPanoramaAsync(int restaurantId, CancellationToken token)
        => Active(restaurantId).AnyAsync(value => value.PackageVersionId == null || value.PanoramaAgreed, token);

    /// <summary>Worker statusu hələ yeniləməsə belə bitmiş müqaviləni qüvvədə saymır.</summary>
    private IQueryable<ContractEntity> Active(int restaurantId)
        => ActiveContracts().Where(value => value.RestaurantId == restaurantId);

    /// <summary>Bütün paket imkanlarının istifadə etdiyi cari müqavilə sərhədini qurur.</summary>
    private IQueryable<ContractEntity> ActiveContracts()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return contracts.Query(value => value.StatusId == StatusIds.Contract(ContractStatus.Active))
            .Where(RestaurantContractEndPolicy.NotEndedAt(now));
    }
}
