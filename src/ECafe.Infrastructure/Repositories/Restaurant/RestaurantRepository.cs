using ECafe.Application.Repositories.Restaurant;
using ECafe.Domain.Enums;
using ECafe.Domain.Services;
using ECafe.Application.Services.Restaurant.Schedule;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.Restaurant
{
    public class RestaurantRepository : BaseRepository<Domain.Entities.Restaurant>, IRestaurantRepository
    {
        public RestaurantRepository(ECafeDbContext context) : base(context)
        {
        }

        /// <summary>İş saatı kilidinin əvvəlki sıfır açarını saxlayır; qeyri-relational sınaqlarda SQL icra etmir.</summary>
        public Task AcquireScheduleLockAsync(int restaurantId, CancellationToken cancellationToken = default)
            => Context.Database.IsRelational()
                ? Context.TransactionLocks.LockAdvisoryAsync(restaurantId, 0, cancellationToken)
                : Task.CompletedTask;

        public Task<bool> HasPendingScheduleChangeAsync(int restaurantId, CancellationToken cancellationToken = default)
            => Context.RestaurantScheduleChanges.AnyAsync(c => c.RestaurantId == restaurantId &&
                c.State == ScheduleChangeState.Pending, cancellationToken);

        /// <summary>Kilidden sonra ayari DB-den scalar oxuyur; evvel track edilmis restoranin kohne flag-ine guvenmir.</summary>
        public Task<bool?> GetReservationPreselectionEnabledAsync(int restaurantId, CancellationToken cancellationToken = default)
            => Query(row => row.Id == restaurantId && row.IsActive)
                .Select(row => (bool?)row.ReservationPreselectionEnabled).SingleOrDefaultAsync(cancellationToken);

        public IQueryable<Domain.Entities.Restaurant> GetActiveRestaurants()
        {
            var activeContractStatusId = StatusIds.Contract(ContractStatus.Active);

            return Query()
                .Include(r => r.RestaurantGroup)
                .Include(r => r.Files)
                .Include(r => r.WorkingHours)
                .AsSplitQuery()
                .Where(r => r.IsActive && r.Contracts.Any(c => c.StatusId == activeContractStatusId));
        }

        public IQueryable<Domain.Entities.Restaurant> GetRestaurantsForList()
        {
            return Query()
                .Include(r => r.RestaurantGroup)
                .Include(r => r.Files)
                .Include(r => r.Contracts)
                .Include(r => r.WorkingHours)
                .Include(r => r.Categories)
                    .ThenInclude(c => c.Items)
                .AsSplitQuery()
                .Where(r => r.IsActive);
        }

        public Task<Domain.Entities.Restaurant?> GetRestaurantInfoAsync(int id)
        {
            return Query()
                .Include(r => r.RestaurantGroup)
                .Include(r => r.Files)
                .Include(r => r.WorkingHours)
                .Include(r => r.DepositRules)
                .Include(r => r.Tables)
                    .ThenInclude(t => t.TableSessions)
                .Include(r => r.Categories)
                    .ThenInclude(c => c.Items)
                        .ThenInclude(i => i.File)
                .Include(r => r.UserRestaurants)
                    .ThenInclude(ur => ur.User)
                        .ThenInclude(u => u.Role)
                .Include(r => r.UserRestaurants)
                    .ThenInclude(ur => ur.User)
                        .ThenInclude(u => u.File)
                .AsSplitQuery()
                .FirstOrDefaultAsync(r => r.Id == id && r.IsActive);
        }

        /// <summary>Public cavabın tələb etdiyi əlaqələri ayrıca oxuyur; bağlanmış masa tarixçəsini və əlaqəsiz menyu/personalı yükləmir.</summary>
        public Task<Domain.Entities.Restaurant?> GetPublicRestaurantInfoAsync(int id,
            PublicRestaurantReadScope scope = PublicRestaurantReadScope.Profile)
        {
            var activeContractStatusId = StatusIds.Contract(ContractStatus.Active);
            var openSession = StatusIds.TableSession(TableSessionStatus.Open);
            var waiter = (int)RoleCode.Waiter;
            var query = Query(r => r.Id == id && r.IsActive &&
                r.Contracts.Any(c => c.StatusId == activeContractStatusId));
            if (scope == PublicRestaurantReadScope.Profile)
                query = query.Include(r => r.RestaurantGroup).Include(r => r.Files).Include(r => r.WorkingHours);
            if (scope is PublicRestaurantReadScope.Profile or PublicRestaurantReadScope.Tables)
                query = query.Include(r => r.Tables.Where(t => t.IsActive))
                    .ThenInclude(t => t.TableSessions.Where(s => s.StatusId == openSession && s.ClosedAt == null));
            if (scope is PublicRestaurantReadScope.Profile or PublicRestaurantReadScope.Menu)
                query = query.Include(r => r.Categories.Where(c => c.IsActive))
                    .ThenInclude(c => c.Items.Where(i => i.IsActive && i.IsAvailable))
                        .ThenInclude(i => i.File);
            if (scope is PublicRestaurantReadScope.Profile or PublicRestaurantReadScope.Staff)
                query = query.Include(r => r.UserRestaurants.Where(ur => ur.IsActive && ur.User.IsActive && ur.RoleId == waiter))
                    .ThenInclude(ur => ur.Role)
                    .Include(r => r.UserRestaurants.Where(ur => ur.IsActive && ur.User.IsActive && ur.RoleId == waiter))
                    .ThenInclude(ur => ur.User)
                        .ThenInclude(u => u.File);
            return query.AsSplitQuery().FirstOrDefaultAsync();
        }

        public Task<bool> HasRestaurantActiveContractAsync(int id)
        {
            var activeContractStatusId = StatusIds.Contract(ContractStatus.Active);

            return Query()
                .AnyAsync(r => r.Id == id && r.Contracts.Any(c => c.StatusId == activeContractStatusId));
        }

        public async Task<bool> IsRestaurantOpenAsync(int restaurantId, DateTimeOffset reservedAt)
        {
            var restaurant = await Query(r => r.Id == restaurantId && r.IsActive)
                .Include(r => r.WorkingHours)
                .SingleOrDefaultAsync();

            if (restaurant is null)
                return false;

            var pending = await Context.RestaurantScheduleChanges.AsNoTracking()
                .Where(c => c.RestaurantId == restaurantId && c.State == ScheduleChangeState.Pending)
                .Select(c => c.ProposedHoursJson).SingleOrDefaultAsync();
            if (pending != null && ScheduleTerms.IsAffected(restaurant.WorkingHours,
                    ScheduleTerms.Deserialize(pending), restaurant.TimeZone, reservedAt.UtcDateTime, null, out _))
                throw new BusinessRuleException(ErrorCode.ScheduleBookingPaused);
            var restaurantLocalTime = RestaurantTimeZoneConverter.ToRestaurantLocalTime(
                reservedAt.ToUniversalTime(),
                restaurant.TimeZone);

            return RestaurantWorkingHoursCalculator.TryGetActiveInterval(
                restaurant.WorkingHours,
                restaurantLocalTime,
                out _);
        }

        /// <summary>Rezervasiya kilidindən sonra iş saatlarını izləməsiz yenidən oxuyur; ümumi Find keşindəki boş və ya köhnə naviqasiyaya etibar etmir.</summary>
        public async Task<DateTime?> GetReservationArrivalCutoffAsync(int restaurantId, DateTimeOffset reservedAt,
            CancellationToken cancellationToken = default)
        {
            var restaurant = await Query(item => item.Id == restaurantId && item.IsActive)
                .Include(item => item.WorkingHours).SingleOrDefaultAsync(cancellationToken);
            return restaurant == null ? null : RestaurantReservationArrivalPolicy.GetCutoffAt(restaurant, reservedAt);
        }
    }
}
