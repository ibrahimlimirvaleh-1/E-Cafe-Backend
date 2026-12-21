using ECafe.Domain.Policies;

namespace ECafe.Application.DTOs.Order;

public sealed record CancelOrderItemsRequest(Guid RequestId, string? Reason, IReadOnlyList<OrderItemCancellationQuantity> Items);
