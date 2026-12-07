using ECafe.Application.DTOs.Payment;

namespace ECafe.Application.Services.Payments.Abstract;

public interface IOrderRefundService
{
    Task<OrderRefundContextResponse> GetContextAsync(int restaurantId, int orderId, CancellationToken token);
    Task<OrderRefundQuoteResponse> QuoteAsync(int restaurantId, int orderId, OrderRefundQuoteRequest request, CancellationToken token);
    Task<OrderRefundOperationResponse> CreateAsync(int restaurantId, int orderId, CreateOrderRefundRequest request, CancellationToken token);
    Task<OrderRefundOperationResponse> GetAsync(int restaurantId, int orderId, int refundId, CancellationToken token);
    Task<OrderRefundOperationResponse> GetByRequestAsync(int restaurantId, int orderId, Guid requestId, CancellationToken token);
    Task<OrderRefundOperationResponse> RefreshAsync(int restaurantId, int orderId, int refundId, CancellationToken token);
    Task<OrderRefundOperationResponse> SimulateAsync(int restaurantId, int orderId, int refundId, string status, CancellationToken token);
}
