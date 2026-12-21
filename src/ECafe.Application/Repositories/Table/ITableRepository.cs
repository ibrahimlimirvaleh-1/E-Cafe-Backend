using ECafe.Application.Repository;

namespace ECafe.Application.Repositories.Table
{
    public interface ITableRepository : IBaseRepository<Domain.Entities.Table>
    {
        Task AcquireWriteLockAsync(int restaurantId, int tableId, CancellationToken token = default);
        Task<ECafe.Shared.DTOs.PaginatedList<ECafe.Application.DTOs.TableSession.WalkInTableOptionResponse>> GetWalkInTablesAsync(
            int restaurantId, int peopleCount, DateTime nowUtc, ECafe.Shared.DTOs.PaginationFilter pagination,
            int? tableId = null, CancellationToken cancellationToken = default);
        Task LoadTranslationsAsync(Domain.Entities.Table owner, CancellationToken cancellationToken = default);

        Task<DateTime?> GetNextReservationAtAsync(int restaurantId, int tableId,
            int excludedReservationId, DateTime originalReservedAtUtc, CancellationToken cancellationToken = default);
        Task<bool> HasTableWithoutOpenSessionAsync(int restaurantId);

        Task<bool> HasAvailableTableForReservationAsync(int restaurantId, DateTimeOffset reservedAt);

        Task<List<Domain.Entities.Table>> GetAvailableTablesForReservationAsync(int restaurantId, DateTimeOffset reservedAt);

        Task<List<ReservationTableAvailability>> GetReservationTableAvailabilityAsync(
            int restaurantId,
            DateTimeOffset reservedAt);

        Task<ReservationTableAvailability?> GetReservationTableAvailabilityAsync(
            int restaurantId,
            int tableId,
            DateTimeOffset reservedAt,
            int? excludedReservationId = null);

        Task<bool> HasOpenTableSessionAsync(int restaurantId, int tableId);

        Task AcquireReservationLockAsync(
            int restaurantId,
            int tableId,
            CancellationToken cancellationToken = default);

        Task<bool> IsTableAvailableForReservationAsync(
            int restaurantId,
            int tableId,
            DateTimeOffset reservedAt,
            int? excludedReservationId = null);

    }
}
