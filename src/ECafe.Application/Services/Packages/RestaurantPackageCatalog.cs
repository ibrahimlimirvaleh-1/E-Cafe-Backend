using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Packages;
using ECafe.Application.Repositories.Packages;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Packages;

public sealed class RestaurantPackageCatalog(IRestaurantPackageRepository packages,
    IBaseRepository<RestaurantPackageVersion> versions, IApplicationDbTransactionFactory transactions, TimeProvider clock)
{
    public async Task<AdminPackageResponse[]> AdminListAsync(CancellationToken token)
    {
        var rows = await packages.Query().OrderBy(value => value.Name).ThenBy(value => value.Id)
            .Include(value => value.Versions.Where(version => version.Version == version.Package.CurrentVersionNumber))
            .ToListAsync(token);
        return rows.Select(value => ToAdmin(value)).ToArray();
    }

    public async Task<AdminPackageResponse> AdminDetailAsync(int id, CancellationToken token)
        => ToAdmin(await packages.Query(value => value.Id == id).Include(value => value.Versions).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.PackageNotFound), history: true);

    public async Task<PublicPackageResponse[]> PublicListAsync(CancellationToken token)
    {
        var rows = await versions.Query(value => value.Version == value.Package.CurrentVersionNumber &&
            !value.Package.IsComingSoon && !value.Package.IsArchived)
            .Include(value => value.Package).OrderBy(value => value.Package.Name).ThenBy(value => value.PackageId)
            .ToListAsync(token);
        return rows.Select(value => new PublicPackageResponse(value.PackageId, value.Package.Name, ToVersion(value))).ToArray();
    }

    public async Task<AdminPackageResponse> CreateAsync(CreatePackageRequest request, CancellationToken token)
    {
        var (name, description) = PackageModulePolicy.Metadata(request.Name, request.InternalDescription);
        var package = await packages.Add(new RestaurantPackage
        {
            Name = name,
            InternalDescription = description,
            DraftModules = PackageModulePolicy.Parse(request.Modules),
            DraftMonthlyPrice = request.MonthlyPrice is { } price ? ContractPricingPolicy.ValidateMonthlyPrice(price) : null,
            IsComingSoon = request.IsComingSoon
        });
        await packages.SaveChangesAsync();
        return ToAdmin(package, history: true);
    }

    public Task<AdminPackageResponse> UpdateMetadataAsync(int id, UpdatePackageMetadataRequest request, CancellationToken token)
    {
        var (name, description) = PackageModulePolicy.Metadata(request.Name, request.InternalDescription);
        return ChangeAsync(id, request.ExpectedRevision, package =>
        {
            package.Name = name;
            package.InternalDescription = description;
        }, token);
    }

    public Task<AdminPackageResponse> UpdateDraftAsync(int id, UpdatePackageDraftRequest request, CancellationToken token)
    {
        var modules = PackageModulePolicy.Parse(request.Modules);
        return ChangeAsync(id, request.ExpectedRevision, package =>
        {
            package.DraftModules = modules;
            if (request.MonthlyPrice is { } price)
                package.DraftMonthlyPrice = ContractPricingPolicy.ValidateMonthlyPrice(price);
        }, token);
    }

    public Task<AdminPackageResponse> PublishAsync(int id, int expectedRevision, CancellationToken token)
        => ChangeAsync(id, expectedRevision, package =>
        {
            if (package.IsComingSoon || package.CurrentVersionNumber == int.MaxValue)
                throw new BusinessRuleException(ErrorCode.PackageVersionUnavailable);
            if (package.DraftMonthlyPrice is not { } price)
                throw new BusinessRuleException(ErrorCode.PackageMonthlyPriceRequired);

            package.Versions.Add(new RestaurantPackageVersion
            {
                Version = ++package.CurrentVersionNumber,
                Modules = package.DraftModules,
                MonthlyPrice = price,
                PublishedAt = clock.GetUtcNow().UtcDateTime
            });
        }, token);

    public Task<AdminPackageResponse> ArchiveAsync(int id, int expectedRevision, CancellationToken token)
        => ChangeAsync(id, expectedRevision, package => package.IsArchived = true, token);

    /// <summary>Müqavilənin seçdiyi versiyanı yoxlayır; yazıdan əvvəl paket kilidi altında təkrar çağırılır.</summary>
    public async Task<RestaurantPackageVersion> RequireCurrentVersionAsync(int versionId, CancellationToken token)
    {
        var version = await versions.Query(value => value.Id == versionId).Include(value => value.Package).SingleOrDefaultAsync(token);
        if (version is null || version.Version != version.Package.CurrentVersionNumber ||
            version.Package.IsArchived || version.Package.IsComingSoon)
            throw new BusinessRuleException(ErrorCode.PackageVersionUnavailable);
        return version;
    }

    /// <summary>Yazı kilidi altında versiyanı və redaktor reviziyasını ardıcıl saxlayır.</summary>
    private async Task<AdminPackageResponse> ChangeAsync(int id, int expectedRevision, Action<RestaurantPackage> change, CancellationToken token)
    {
        await using var transaction = await transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, token);
        await packages.AcquireWriteLockAsync(id, token);
        var package = await packages.QueryTracked(value => value.Id == id).Include(value => value.Versions).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.PackageNotFound);
        if (expectedRevision <= 0 || package.Revision != expectedRevision || package.Revision == int.MaxValue)
            throw new BusinessRuleException(ErrorCode.PackageChanged);
        if (package.IsArchived)
            throw new BusinessRuleException(ErrorCode.PackageVersionUnavailable);

        change(package);
        package.Revision++;
        await packages.SaveChangesAsync();
        await transaction.CommitAsync(token);
        return ToAdmin(package, history: true);
    }

    /// <summary>Admin oxunuşunda cari buraxılışı və soruşulan tarixçəni ayrı göstərir.</summary>
    private static AdminPackageResponse ToAdmin(RestaurantPackage value, bool history = false)
        => new(value.Id, value.Name, value.InternalDescription, value.Revision, value.IsComingSoon, value.IsArchived,
            PackageModulePolicy.Codes(value.DraftModules),
            value.Versions.SingleOrDefault(version => version.Version == value.CurrentVersionNumber) is { } current ? ToVersion(current) : null,
            history ? value.Versions.OrderByDescending(version => version.Version).Select(ToVersion).ToArray() : null,
            value.DraftMonthlyPrice);

    /// <summary>Yayımlanmış versiyanın sabit tərkibini cavaba çevirir.</summary>
    private static PackageVersionResponse ToVersion(RestaurantPackageVersion value)
        => new(value.Id, value.Version, PackageModulePolicy.Codes(value.Modules), value.PublishedAt, value.MonthlyPrice);
}
