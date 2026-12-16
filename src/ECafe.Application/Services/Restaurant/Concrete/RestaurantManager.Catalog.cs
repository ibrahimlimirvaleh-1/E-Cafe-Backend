using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Pagination;
using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Services;
using ECafe.Shared.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Restaurant.Concrete;

public partial class RestaurantManager
{
    public async Task<PaginatedList<PublicRestaurantListItemDto>> GetPublicRestaurantsAsync(
        PaginationFilter filter, string? search, DateOnly? reservationDate,
        PublicRestaurantCatalogFilter? catalogFilter = null, CancellationToken cancellationToken = default)
    {
        filter = PaginationFilterNormalizer.Normalize(filter);
        catalogFilter ??= new();
        ValidateCatalogFilter(catalogFilter);
        var now = _clock.GetUtcNow();
        var query = _restaurantRepository.GetActiveRestaurants();
        search = NormalizeFilter(search);
        if (search is not null)
            query = RestaurantSearchQuery.Search(query, search, GetContentLanguageId(), true);
        if (catalogFilter.RestaurantGroupId.HasValue)
            query = query.Where(row => row.RestaurantGroupId == catalogFilter.RestaurantGroupId.Value && row.RestaurantGroup != null);

        var filterByDeposit = catalogFilter.DepositFreeOnly || catalogFilter.MaxDepositAmount.HasValue;
        var requiresGlobalEvaluation = catalogFilter.OpenNow || filterByDeposit;
        var totalCount = requiresGlobalEvaluation ? 0 : await query.CountAsync(cancellationToken);
        var skip = (int)Math.Min((long)(filter.PageNumber - 1) * filter.PageSize, int.MaxValue);
        // Saat qurşağı qaydası SQL-də təkrarlanmır; bütün kataloqdan yalnız kiçik metadata oxunur.
        IQueryable<Domain.Entities.Restaurant> candidateQuery = query.OrderBy(row => row.Name).ThenBy(row => row.Id);
        if (!requiresGlobalEvaluation)
            candidateQuery = candidateQuery.Skip(skip).Take(filter.PageSize);
        var candidates = catalogFilter.OpenNow ? await candidateQuery
            .Select(row => new CatalogCandidate
            {
                Id = row.Id, TimeZone = row.TimeZone,
                WorkingHours = row.WorkingHours.ToList()
            }).ToListAsync(cancellationToken)
            : await candidateQuery.Select(row => new CatalogCandidate { Id = row.Id, TimeZone = row.TimeZone })
                .ToListAsync(cancellationToken);
        if (catalogFilter.OpenNow)
            candidates = candidates.Where(row => RestaurantWorkingHoursCalculator.TryGetActiveInterval(
                row.WorkingHours, RestaurantTimeZoneConverter.ToRestaurantLocalTime(now, row.TimeZone), out _)).ToList();

        var deposits = filterByDeposit
            ? await GetCatalogDepositsAsync(candidates, reservationDate, now, cancellationToken)
            : new Dictionary<int, CatalogDeposit>();
        if (filterByDeposit)
            candidates = candidates.Where(row =>
                (!catalogFilter.DepositFreeOnly || deposits[row.Id].Amount == 0m) &&
                (!catalogFilter.MaxDepositAmount.HasValue || deposits[row.Id].Amount <= catalogFilter.MaxDepositAmount.Value)).ToList();

        if (requiresGlobalEvaluation) totalCount = candidates.Count;
        var page = requiresGlobalEvaluation ? candidates.Skip(skip).Take(filter.PageSize).ToList() : candidates;
        if (!filterByDeposit)
            deposits = await GetCatalogDepositsAsync(page, reservationDate, now, cancellationToken);
        var ids = page.Select(row => row.Id).ToArray();
        var restaurants = ids.Length == 0 ? [] : await query.Where(row => ids.Contains(row.Id))
            .OrderBy(row => row.Name).ThenBy(row => row.Id).ToListAsync(cancellationToken);
        var response = (await Task.WhenAll(restaurants.Select(row => MapToPublicListItemAsync(row, now)))).ToList();
        var campaigns = await _campaignDiscovery.GetAsync(ids, cancellationToken);
        foreach (var item in response)
        {
            item.Campaigns = campaigns.GetValueOrDefault(item.Id, ECafe.Application.DTOs.RestaurantCampaigns.PublicCampaignSummary.Empty);
            item.DepositAmount = deposits[item.Id].Amount;
            item.DepositDate = deposits[item.Id].Date;
        }
        return new(response, totalCount, filter.PageNumber, filter.PageSize);
    }

    /// <summary>Yalnız public kataloqdakı restoranların kanonik qruplarını bütün səhifələr üzrə SQL-də təkrarsız oxuyur.</summary>
    public Task<List<PublicRestaurantGroupDto>> GetPublicRestaurantGroupsAsync(CancellationToken cancellationToken = default)
        => _restaurantRepository.GetActiveRestaurants()
            .Where(row => row.RestaurantGroupId.HasValue && row.RestaurantGroup != null)
            .Select(row => new { Id = row.RestaurantGroupId!.Value, row.RestaurantGroup!.Name })
            .Distinct().OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new PublicRestaurantGroupDto(row.Id, row.Name)).ToListAsync(cancellationToken);

    /// <summary>Məbləğ və qrup identifikatorunu serverdə yoxlayır; boş maksimum məbləği limitsiz saxlayır.</summary>
    private static void ValidateCatalogFilter(PublicRestaurantCatalogFilter filter)
    {
        if (filter.MaxDepositAmount < 0m)
            throw new BadRequestException(ErrorCode.CatalogDepositAmountInvalid);
        if (filter.RestaurantGroupId <= 0)
            throw new BadRequestException(ErrorCode.InvalidRestaurantGroupId);
    }

    /// <summary>Seçilmiş tarixi, yaxud hər restoranın yerli bu gününü istifadə edir; qaydaları tarix üzrə toplu oxuyub qaydasız günü sıfır saxlayır.</summary>
    private async Task<Dictionary<int, CatalogDeposit>> GetCatalogDepositsAsync(
        IReadOnlyCollection<CatalogCandidate> candidates, DateOnly? requestedDate, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, CatalogDeposit>();
        foreach (var dateGroup in candidates.GroupBy(row => requestedDate ?? DateOnly.FromDateTime(
            RestaurantTimeZoneConverter.ToRestaurantLocalTime(now, row.TimeZone).DateTime)))
        {
            var amounts = await _restaurantDepositService.GetAmountsForDateAsync(
                dateGroup.Select(row => row.Id).ToArray(), dateGroup.Key, cancellationToken);
            foreach (var candidate in dateGroup)
                result[candidate.Id] = new(dateGroup.Key, amounts.GetValueOrDefault(candidate.Id));
        }
        return result;
    }

}
