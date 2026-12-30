using ECafe.Application.Repositories.RestaurantContract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.RestaurantContract
{
    public class RestaurantContractRepository
        : BaseRepository<Domain.Entities.RestaurantContract>, IRestaurantContractRepository
    {
        public RestaurantContractRepository(ECafeDbContext context) : base(context)
        {
        }

        public Task<List<Domain.Entities.RestaurantContract>> GetByRestaurantAsync(int restaurantId)
            => Query(x => x.RestaurantId == restaurantId)
                .Include(x => x.Status)
                .Include(x => x.File)
                .Include(x => x.SignedByUser)
                .Include(x => x.PackageVersion)
                .OrderByDescending(x => x.StartDate)
                .ThenByDescending(x => x.Id)
                .ToListAsync();

        public Task<Domain.Entities.RestaurantContract?> GetActiveByRestaurantAsync(int restaurantId)
        {
            var nowUtc = DateTime.UtcNow;

            return Query(x =>
                    x.RestaurantId == restaurantId &&
                    x.StatusId == ActiveStatusId &&
                    (!x.EndDate.HasValue || x.EndDate >= nowUtc))
                .Include(x => x.Status)
                .Include(x => x.File)
                .Include(x => x.SignedByUser)
                .Include(x => x.PackageVersion)
                .FirstOrDefaultAsync();
        }

        public Task<Domain.Entities.RestaurantContract?> GetTrackedByRestaurantAsync(int restaurantId, int contractId)
            => QueryTracked(x => x.RestaurantId == restaurantId && x.Id == contractId)
                .FirstOrDefaultAsync();

        public Task<bool> HasActiveContractAsync(int restaurantId)
        {
            var nowUtc = DateTime.UtcNow;

            return Query(x =>
                    x.RestaurantId == restaurantId &&
                    x.StatusId == ActiveStatusId &&
                    (!x.EndDate.HasValue || x.EndDate >= nowUtc))
                .AnyAsync();
        }

        public Task<List<Domain.Entities.RestaurantContract>> GetExpiredActiveContractsAsync(DateTime nowUtc, int batchSize)
            => Query(x =>
                    x.StatusId == ActiveStatusId &&
                    x.EndDate.HasValue &&
                    x.EndDate < nowUtc)
                .OrderBy(x => x.EndDate)
                .Take(batchSize)
                .ToListAsync();

        public Task<List<Domain.Entities.RestaurantContract>> GetScheduledContractsDueForActivationAsync(DateTime nowUtc, int batchSize)
            => Query(x =>
                    x.StatusId == ScheduledStatusId &&
                    x.StartDate <= nowUtc &&
                    x.EndDate.HasValue &&
                    x.EndDate > nowUtc)
                .OrderBy(x => x.StartDate)
                .Take(batchSize)
                .ToListAsync();

        public Task<List<Domain.Entities.RestaurantContract>> GetContractsNeedingExpiryReminderAsync(DateTime nowUtc, int batchSize)
            => QueryTracked(x =>
                    x.StatusId == ActiveStatusId &&
                    x.EndDate.HasValue &&
                    x.EndDate.Value > nowUtc &&
                    x.ExpiryReminderAt.HasValue &&
                    x.ExpiryReminderAt.Value <= nowUtc &&
                    !x.ExpiryReminderSentAt.HasValue)
                .OrderBy(x => x.ExpiryReminderAt)
                .Take(batchSize)
                .ToListAsync();

        private static int ActiveStatusId =>
            StatusIds.Contract(ContractStatus.Active);

        private static int ScheduledStatusId =>
            StatusIds.Contract(ContractStatus.Scheduled);
    }
}
