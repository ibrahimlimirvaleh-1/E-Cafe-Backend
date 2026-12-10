using ECafe.Application.Repositories.Item;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.Item
{
    public class ItemRepository : BaseRepository<Domain.Entities.Item>, IItemRepository
    {
        public ItemRepository(ECafeDbContext context) : base(context)
        {
        }

        /// <summary>Raziliq transaction-inda evvel mehsullari, sonra onlarin cari kateqoriyalarini share kilidi ile sabit saxlayir; stok ve menyunu deyismir.</summary>
        public async Task LockOfferCatalogAsync(int restaurantId, int[] itemIds, CancellationToken cancellationToken = default)
        {
            if (!Context.Database.IsRelational() || itemIds.Length == 0) return;
            await Context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM catalog.items WHERE restaurant_id = {restaurantId} AND id = ANY({itemIds}) ORDER BY id FOR SHARE", cancellationToken);
            await Context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM catalog.categories WHERE restaurant_id = {restaurantId} AND id IN (SELECT category_id FROM catalog.items WHERE restaurant_id = {restaurantId} AND id = ANY({itemIds})) ORDER BY id FOR SHARE", cancellationToken);
        }

        /// <summary>Yoxlanmış izlənən məhsulun deaktiv dillər daxil bütün tərcümələrini dəyişiklik üçün yükləyir.</summary>
        public Task LoadTranslationsAsync(Domain.Entities.Item owner, CancellationToken cancellationToken = default)
            => Context.Entry(owner).Collection(entity => entity.Translations).Query()
                .IgnoreQueryFilters().LoadAsync(cancellationToken);
    }
}
