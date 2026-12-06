using System.Linq.Expressions;
using ECafe.Application.DTOs.Order;
using ECafe.Domain.Entities;

namespace ECafe.Application.Mappings;

public static class WorkspaceOrderMapper
{
    public static readonly Expression<Func<Order, WorkspaceOrderListItem>> Summary = order => new()
    {
        Id = order.Id, RestaurantId = order.RestaurantId, TableId = order.TableId,
        TableName = string.IsNullOrWhiteSpace(order.Table.Name) ? "Masa-" + order.Table.TableNo : order.Table.Name,
        TableSessionId = order.TableSessionId, ReservationId = order.ReservationId, WaiterUserId = order.WaiterUserId,
        SourceId = order.SourceId, StatusId = order.StatusId, OpenedAt = order.OpenedAt,
        SentToKitchenAt = order.SentToKitchenAt, AcceptedAt = order.AcceptedAt, PreparingAt = order.PreparingAt,
        ReadyAt = order.ReadyAt, ServedAt = order.ServedAt, ClosedAt = order.ClosedAt, CancelledAt = order.CancelledAt,
        OriginalQuantity = order.OrderItems.Where(line => !line.IsDeleted).Sum(line => (int?)line.Quantity) ?? 0,
        CancelledQuantity = order.OrderItems.Where(line => !line.IsDeleted).Sum(line => (int?)line.CancelledQuantity) ?? 0,
        RemainingQuantity = order.OrderItems.Where(line => !line.IsDeleted).Sum(line => (int?)(line.Quantity - line.CancelledQuantity)) ?? 0,
        Subtotal = order.OrderItems.Where(line => !line.IsDeleted).Sum(line => (decimal?)line.LineTotal) ?? 0,
        CancellationRequestStatusId = order.CancellationRequest == null ? null : (int?)order.CancellationRequest.StatusId
    };

    private static readonly Func<Order, WorkspaceOrderListItem> MapSummary = Summary.Compile();

    /// <summary>Sifaris merhelesini masa sessiyasindan ayri qaytarir; emeliyyat icazesi ve daxili odenis rekvizitleri acilmir.</summary>
    public static WorkspaceOrderDetailResponse Detail(Order order, WorkspaceOrderBillResponse? bill, string timeZone,
        WorkspaceOrderSessionResponse? session = null)
        => new(MapSummary(order), order.OrderItems.Where(line => !line.IsDeleted).OrderBy(line => line.Id)
                .Select(line => new OrderLineResponse(line.Id, line.ItemId, line.NameSnapshot, line.Quantity,
                    line.UnitPriceSnapshot, line.LineTotal, line.Note, line.CancelledQuantity)).ToList(),
            order.Note, order.CancellationReason, OrderCancellationRequestMapper.Map(order.CancellationRequest), bill, timeZone)
            { Session = session };
}
