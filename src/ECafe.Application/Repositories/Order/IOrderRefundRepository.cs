using ECafe.Application.Repository;
using ECafe.Domain.Entities;

namespace ECafe.Application.Repositories.Order;

public interface IOrderRefundRepository : IBaseRepository<OrderRefund>
{
    Task<List<OrderRefund>> GetLedgerAsync(IReadOnlyCollection<int> paymentIds, CancellationToken token);
    Task<OrderRefund?> FindByRequestAsync(int restaurantId, Guid requestId, CancellationToken token);
    Task<OrderRefund?> FindForUpdateAsync(int restaurantId, int orderId, int refundId, CancellationToken token);
    Task SaveRefundChangesAsync();
    Task ReloadAsync(OrderRefund refund, CancellationToken token);
}
