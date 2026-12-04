using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Pagination;
using ECafe.Application.DTOs.InventoryItem;
using ECafe.Application.Mappings;
using ECafe.Domain.Policies;
using System.Globalization;
using ECafe.Application.Repositories.InventoryItem;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Unit;
using ECafe.Application.Repository;
using ECafe.Application.Services.InventoryItem.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECafe.Application.Services.InventoryItem.Concrete
{
    public class InventoryItemManager : BaseManager, IInventoryItemService
    {
        private readonly IRestaurantRepository _restaurantRepository;
        private readonly IInventoryItemRepository _inventoryItemRepository;
        private readonly IUnitRepository _unitRepository;
        private readonly IApplicationDbTransactionFactory _transactions;

        public InventoryItemManager(
            IHttpContextAccessor httpContextAccessor,
            IMapper mapper,
            IConfiguration configuration,
            IRestaurantRepository restaurantRepository,
            IInventoryItemRepository inventoryItemRepository,
            IUnitRepository unitRepository,
            IApplicationDbTransactionFactory transactions)
            : base(httpContextAccessor, mapper, configuration)
        {
            _restaurantRepository = restaurantRepository;
            _inventoryItemRepository = inventoryItemRepository;
            _unitRepository = unitRepository;
            _transactions = transactions;
        }

        public async Task<InventoryItemDto> CreateAsync(int restaurantId, CreateInventoryItemRequest request)
        {
            if (request is null)
                throw new BusinessRuleException(ErrorCode.RequestCannotBeNull);

            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            var itemName = request.Name.Trim();

            var restaurant = await _restaurantRepository.GetRestaurantInfoAsync(restaurantId);
            if (restaurant is null)
                throw new NotFoundException(ErrorCode.RestaurantNotFound);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var unit = await _unitRepository.GetByIdAsync(request.UnitId);
            if (unit is null)
                throw new NotFoundException(ErrorCode.UnitNotFound);

            var inventoryItemExists = await _inventoryItemRepository.CheckExistAsync(x =>
                x.RestaurantId == restaurantId &&
                x.Name == itemName);

            if (inventoryItemExists)
                throw new BusinessRuleException(ErrorCode.InventoryItemAlreadyExists, new { name = itemName });

            var inventoryItem = Mapper.Map<Domain.Entities.InventoryItem>(request);
            inventoryItem.RestaurantId = restaurantId;
            ContentTranslationCollectionPolicy.Apply(inventoryItem.Translations,
                ContentTranslationRequestMapper.MapInventoryItem(inventoryItem.Id, request.Translations),
                ContentTranslationRequestMapper.Canonical(inventoryItem), ContentTranslationMapper.Copy);

            await _inventoryItemRepository.Add(inventoryItem);
            await _inventoryItemRepository.SaveChangesAsync();

            inventoryItem.Unit = unit;

            return Mapper.Map<InventoryItemDto>(inventoryItem);
        }

        public async Task<PaginatedList<InventoryItemDto>> ListAsync(
            PaginationFilter paginationFilter,
            string? search,
            bool onlyLowStock,
            int restaurantId)
        {
            var restaurant = await _restaurantRepository.GetRestaurantInfoAsync(restaurantId);
            if (restaurant is null)
                throw new NotFoundException(ErrorCode.RestaurantNotFound);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var normalizedFilter = PaginationFilterNormalizer.Normalize(paginationFilter);
            var normalizedSearch = NormalizeSearch(search);

            var query = _inventoryItemRepository.Query(x => x.RestaurantId == restaurantId)
                .Include(x => x.Unit)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(normalizedSearch))
            {
                var languageId = TranslationPolicy.LanguageId(CultureInfo.CurrentUICulture.Name);
                query = query.Where(x => x.Name.ToLower().Contains(normalizedSearch) || x.Translations.Any(row =>
                    (row.LanguageId == languageId || row.LanguageId == TranslationPolicy.DefaultLanguageId) && row.Name != null && row.Name.ToLower().Contains(normalizedSearch)));
            }

            if (onlyLowStock)
                query = query.Where(x => x.QuantityOnHand <= x.LowStockThreshold);

            query = query.OrderBy(x => x.Name);

            var paginatedItems = await PaginatedList<Domain.Entities.InventoryItem>.CreateAsync(
                query,
                normalizedFilter.PageNumber,
                normalizedFilter.PageSize);

            var itemDtos = Mapper.Map<List<InventoryItemDto>>(paginatedItems.Items);

            return new PaginatedList<InventoryItemDto>(
                itemDtos,
                paginatedItems.TotalCount,
                paginatedItems.PageIndex,
                normalizedFilter.PageSize);
        }

        public async Task<InventoryItemDto> GetByIdAsync(int restaurantId, int inventoryItemId)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            if (inventoryItemId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidInventoryItemId);

            var restaurant = await _restaurantRepository.GetRestaurantInfoAsync(restaurantId);
            if (restaurant is null)
                throw new NotFoundException(ErrorCode.RestaurantNotFound);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var inventoryItem = await _inventoryItemRepository
                .Query(x => x.RestaurantId == restaurantId && x.Id == inventoryItemId)
                .Include(x => x.Unit)
                .FirstOrDefaultAsync();

            return inventoryItem is null
                ? throw new NotFoundException(ErrorCode.InventoryItemNotFound)
                : Mapper.Map<InventoryItemDto>(inventoryItem);
        }

        /// <summary>Ayrılmış stokun vahidini və aktivliyini qoruyur; sərbəst stok vahidi dəyişərsə mayanı eyni kilid altında etibarsız edir.</summary>
        public async Task<InventoryItemDto> UpdateAsync(
            UpdateInventoryItemRequest request,
            int restaurantId,
            int inventoryItemId)
        {
            if (request is null)
                throw new BusinessRuleException(ErrorCode.RequestCannotBeNull);

            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            if (inventoryItemId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidInventoryItemId);

            var restaurant = await _restaurantRepository.GetRestaurantInfoAsync(restaurantId);
            if (restaurant is null)
                throw new NotFoundException(ErrorCode.RestaurantNotFound);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _inventoryItemRepository.LockForStockChangeAsync(restaurantId, [inventoryItemId]);
            var inventoryItem = await _inventoryItemRepository
                .QueryTracked(x => x.Id == inventoryItemId && x.RestaurantId == restaurantId)
                .FirstOrDefaultAsync();
            if (inventoryItem is null)
                throw new NotFoundException(ErrorCode.InventoryItemNotFound);

            await _inventoryItemRepository.LoadTranslationsAsync(inventoryItem);

            var itemName = request.Name.Trim();

            var unit = await _unitRepository.GetByIdAsync(request.UnitId);
            if (unit is null)
                throw new NotFoundException(ErrorCode.UnitNotFound);

            var inventoryItemExists = await _inventoryItemRepository.CheckExistAsync(x =>
                x.RestaurantId == restaurantId &&
                x.Id != inventoryItemId &&
                x.Name == itemName);

            if (inventoryItemExists)
                throw new BusinessRuleException(ErrorCode.InventoryItemAlreadyExists, new { name = itemName });

            if (inventoryItem.QuantityReserved > 0 && (inventoryItem.UnitId != request.UnitId || !request.IsActive))
                throw new BusinessRuleException(ErrorCode.InventoryStockReserved);
            if (inventoryItem.UnitId != request.UnitId) inventoryItem.StockCostValue = null;
            Mapper.Map(request, inventoryItem);
            ContentTranslationCollectionPolicy.Apply(inventoryItem.Translations,
                ContentTranslationRequestMapper.MapInventoryItem(inventoryItem.Id, request.Translations),
                ContentTranslationRequestMapper.Canonical(inventoryItem), ContentTranslationMapper.Copy);

            await _inventoryItemRepository.SaveChangesAsync();
            await transaction.CommitAsync();

            inventoryItem.Unit = unit;

            return Mapper.Map<InventoryItemDto>(inventoryItem);
        }

        /// <summary>Ayrılmış stoku olmayan məhsulu stok kilidində yumşaq silir; fiziki qalıq dəyişmir.</summary>
        public Task<DeleteOrDeactivateResponse> DeleteAsync(int restaurantId, int inventoryItemId)
            => ChangeActivityAsync(restaurantId, inventoryItemId, false, true);

        public Task<DeleteOrDeactivateResponse> ActivateAsync(int restaurantId, int inventoryItemId)
            => ChangeActivityAsync(restaurantId, inventoryItemId, true, false);

        public Task<DeleteOrDeactivateResponse> DeActivateAsync(int restaurantId, int inventoryItemId)
            => ChangeActivityAsync(restaurantId, inventoryItemId, false, false);

        /// <summary>Aktivlik dəyişikliyini resept rezervi ilə eyni stok kilidində saxlayır; ayrılmış ərzağın deaktivliyini və silinməsini dayandırır.</summary>
        private async Task<DeleteOrDeactivateResponse> ChangeActivityAsync(int restaurantId, int inventoryItemId, bool active, bool deleted)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            var inventoryItem = await GetInventoryItemForMutationAsync(restaurantId, inventoryItemId);
            if (!active && inventoryItem.QuantityReserved > 0) throw new BusinessRuleException(ErrorCode.InventoryStockReserved);
            inventoryItem.IsActive = active;
            if (deleted) inventoryItem.IsDeleted = true;
            await _inventoryItemRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return Mapper.Map<DeleteOrDeactivateResponse>(inventoryItem);
        }

        private static string? NormalizeSearch(string? search)
            => string.IsNullOrWhiteSpace(search) ? null : search.Trim().ToLower();

        /// <summary>Restoran icazəsini yoxlayır və stok sətrini kilidlədikdən sonra ən son izlənən nüsxəni yükləyir.</summary>
        private async Task<Domain.Entities.InventoryItem> GetInventoryItemForMutationAsync(
            int restaurantId,
            int inventoryItemId)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            if (inventoryItemId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidInventoryItemId);

            var restaurant = await _restaurantRepository.GetRestaurantInfoAsync(restaurantId);
            if (restaurant is null)
                throw new NotFoundException(ErrorCode.RestaurantNotFound);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            await _inventoryItemRepository.LockForStockChangeAsync(restaurantId, [inventoryItemId]);
            var inventoryItem = await _inventoryItemRepository.GetInventoryByRestaurantIdAsync(inventoryItemId, restaurantId);
            return inventoryItem ?? throw new NotFoundException(ErrorCode.InventoryItemNotFound);
        }
    }
}
