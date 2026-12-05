using ECafe.Application.DTOs.Order;

namespace ECafe.Application.Services.Orders.Abstract;

public interface IOrderItemCancellationService
{
    Task<SessionOrderResponse> CancelForWaiterAsync(int restaurantId, int sessionId, int orderId, CancelOrderItemsRequest request, CancellationToken token = default);
    Task<CustomerSessionOrderResponse> CancelForCustomerAsync(int sessionId, int orderId, CancelOrderItemsRequest request, CancellationToken token = default);
}
