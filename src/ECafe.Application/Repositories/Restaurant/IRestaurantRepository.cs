using ECafe.Application.Repository;

namespace ECafe.Application.Repositories.Restaurant
{
    public interface IRestaurantRepository : IBaseRepository<Domain.Entities.Restaurant>
    {

        Task AcquireScheduleLockAsync(int restaurantId, CancellationToken cancellationToken = default);
        Task<bool> HasPendingScheduleChangeAsync(int restaurantId, CancellationToken cancellationToken = default);
        Task<bool?> GetReservationPreselectionEnabledAsync(int restaurantId, CancellationToken cancellationToken = default);
        IQueryable<Domain.Entities.Restaurant> GetActiveRestaurants();

        IQueryable<Domain.Entities.Restaurant> GetRestaurantsForList();

        Task<Domain.Entities.Restaurant?> GetRestaurantInfoAsync(int id);

        Task<Domain.Entities.Restaurant?> GetPublicRestaurantInfoAsync(int id,
            PublicRestaurantReadScope scope = PublicRestaurantReadScope.Profile);

        Task<bool> HasRestaurantActiveContractAsync(int id);

        Task<bool> IsRestaurantOpenAsync(int restaurantId, DateTimeOffset reservedAt);
        Task<DateTime?> GetReservationArrivalCutoffAsync(int restaurantId, DateTimeOffset reservedAt,
            CancellationToken cancellationToken = default);
    }
}
