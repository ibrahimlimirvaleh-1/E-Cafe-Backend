using ECafe.Application.DTOs.Order;

namespace ECafe.Application.Services.Orders.Abstract;

public interface IClosedSaleCorrectionService
{
    Task<ClosedSaleCorrectionContext> GetContextAsync(int restaurantId, int orderId, CancellationToken token);
    Task<ClosedSaleCorrectionReceipt> RecordAsync(int restaurantId, int orderId, ClosedSaleCorrectionRequest request, CancellationToken token);
    Task<ClosedSaleCorrectionReceipt> GetByRequestAsync(int restaurantId, int orderId, Guid requestId, CancellationToken token);
}
