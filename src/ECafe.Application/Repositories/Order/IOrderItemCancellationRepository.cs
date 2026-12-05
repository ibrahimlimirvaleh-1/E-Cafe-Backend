using ECafe.Application.Repository;
using ECafe.Domain.Entities;

namespace ECafe.Application.Repositories.Order;

public interface IOrderItemCancellationRepository : IBaseRepository<OrderItemCancellation>
{
    Task LockRequestAsync(int restaurantId, Guid requestId, CancellationToken cancellationToken);
}
