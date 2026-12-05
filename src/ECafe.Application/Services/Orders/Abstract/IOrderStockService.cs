using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Orders.Abstract;

public interface IOrderStockService
{
    Task ReserveAsync(Order order, CancellationToken cancellationToken);
    Task ConsumeAsync(Order order, CancellationToken cancellationToken);
    Task ReleaseAsync(Order order, CancellationToken cancellationToken);
    Task ReleaseItemsAsync(Order order, IReadOnlyDictionary<int, int> quantities, CancellationToken cancellationToken);
}
