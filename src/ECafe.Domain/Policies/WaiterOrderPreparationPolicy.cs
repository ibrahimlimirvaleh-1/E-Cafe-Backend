using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Order = ECafe.Domain.Entities.Order;

namespace ECafe.Domain.Policies;

public static class WaiterOrderPreparationPolicy
{
    /// <summary>Ofisiant axınına ayrılmış, ləğv edilməmiş açıq sifarişin ilk hazır vəziyyətini yoxlayır.</summary>
    public static bool CanMarkReady(Order order)
    {
        if (!order.UsesWaiterPreparation || order.IsDeleted || order.ClosedAt.HasValue ||
            order.SentToKitchenAt.HasValue || order.AcceptedAt.HasValue || order.PreparingAt.HasValue ||
            order.ReadyAt.HasValue || order.ServedAt.HasValue || order.CancelledAt.HasValue ||
            order.CancellationRequest?.StatusId is OrderCancellationRequestStatus.AwaitingWaiter or OrderCancellationRequestStatus.PendingKitchen)
            return false;

        return order.SourceId == (int)OrderSource.Customer
            ? CustomerOrderSubmissionPolicy.CanApprove(order)
            : order.SourceId == (int)OrderSource.Waiter &&
              order.StatusId == StatusIds.Build(StatusType.Order, (int)OrderStatus.Created) &&
              order.OrderItems.Any(line => !line.IsDeleted && line.Quantity > line.CancelledQuantity) &&
              !order.OrderItems.Any(line => !line.IsDeleted &&
                  (line.Quantity <= 0 || line.CancelledQuantity < 0 || line.CancelledQuantity > line.Quantity));
    }

    /// <summary>Əvvəl saxlanmış hazır nəticəni mətbəxə göndəriş və ya yeni status dəyişikliyi olmadan tanıyır.</summary>
    public static bool AlreadyMarkedReady(Order order)
        => order.UsesWaiterPreparation && !order.IsDeleted && order.ClosedAt == null && order.SentToKitchenAt == null &&
           order.ReadyAt.HasValue &&
           (order.StatusId == StatusIds.Build(StatusType.Order, (int)OrderStatus.Ready) ||
            order.StatusId == StatusIds.Build(StatusType.Order, (int)OrderStatus.Served));

    /// <summary>Faktiki hazırlıq və hazır vaxtlarını saxlayır; mətbəxə göndəriş vaxtı yaratmır.</summary>
    public static void Apply(Order order, int actor, DateTime readyAt)
    {
        if (!CanMarkReady(order))
            throw new BusinessRuleException(ErrorCode.WaiterOrderCannotMarkReady);

        if (order.SourceId == (int)OrderSource.Customer)
        {
            order.WaiterUserId = actor;
            order.AcceptedAt = readyAt;
            order.AcceptedByUserId = actor;
        }
        order.PreparingAt = readyAt;
        order.PreparingByUserId = actor;
        order.ReadyAt = readyAt;
        order.ReadyByUserId = actor;
        order.StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Ready);
    }
}
