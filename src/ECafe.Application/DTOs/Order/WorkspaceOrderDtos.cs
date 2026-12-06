namespace ECafe.Application.DTOs.Order;

public sealed class WorkspaceOrderRequest
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int? StatusId { get; init; }
    public string? StatusGroup { get; init; }
    public int? SourceId { get; init; }
    public int? TableId { get; init; }
    public string? Search { get; init; }
}

public sealed class WorkspaceRestaurantRequest
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 100;
    public string? Search { get; init; }
    public int? RestaurantId { get; init; }
}

public sealed record WorkspaceRestaurantOption(int Id, string Name, string? BranchName, string TimeZone);

public sealed record WorkspaceOrderListItem
{
    public int Id { get; init; }
    public int RestaurantId { get; init; }
    public int TableId { get; init; }
    public string TableName { get; init; } = "";
    public int? TableSessionId { get; init; }
    public int? ReservationId { get; init; }
    public int? WaiterUserId { get; init; }
    public int SourceId { get; init; }
    public int StatusId { get; init; }
    public DateTime OpenedAt { get; init; }
    public DateTime? SentToKitchenAt { get; init; }
    public DateTime? AcceptedAt { get; init; }
    public DateTime? PreparingAt { get; init; }
    public DateTime? ReadyAt { get; init; }
    public DateTime? ServedAt { get; init; }
    public DateTime? ClosedAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public int OriginalQuantity { get; init; }
    public int CancelledQuantity { get; init; }
    public int RemainingQuantity { get; init; }
    public decimal Subtotal { get; init; }
    public int? CancellationRequestStatusId { get; init; }
}

// Bu meblegler tek sifarise deyil, butun masa sessiyasina aiddir.
public sealed record WorkspaceOrderBillResponse(decimal? TotalAmount, decimal? DepositCreditAmount,
    decimal? PaidAmount, decimal? RemainingAmount, bool HasPendingPayment, bool RequiresReview);

public sealed record WorkspaceOrderSessionResponse(int Id, int StatusId, DateTime OpenedAt, DateTime? ClosedAt);

public sealed record WorkspaceOrderDetailResponse(WorkspaceOrderListItem Order,
    IReadOnlyList<OrderLineResponse> Items, string? Note, string? CancellationReason,
    OrderCancellationRequestResponse? CancellationRequest, WorkspaceOrderBillResponse? Bill, string TimeZone)
{
    public WorkspaceOrderSessionResponse? Session { get; init; }
}
