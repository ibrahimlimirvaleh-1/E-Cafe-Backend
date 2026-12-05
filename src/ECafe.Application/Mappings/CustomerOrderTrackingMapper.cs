using ECafe.Application.DTOs.Order;
using ECafe.Domain.Policies;
using static ECafe.Application.Mappings.OrderMappingValues;

namespace ECafe.Application.Mappings;

public static class CustomerOrderTrackingMapper
{
    /// <summary>Yalnız müştəriyə lazım olan sessiya sahələrini seçir; daxili qeydlər, işçi ID-ləri və maliyyə rekvizitləri yüklənmir.</summary>
    public static IQueryable<CustomerTableSessionResponse> ProjectSessions(IQueryable<Domain.Entities.TableSession> query)
    {
        var available = query.Where(CustomerOrderSubmissionPolicy.AvailableAt(DateTime.UtcNow));
        return query.Select(session => new CustomerTableSessionResponse(session.Id, session.RestaurantId,
            session.Restaurant.Name, session.TableId, TableName(session.Table), session.ReservationId,
            session.StatusId, AsUtc(session.OpenedAt), AsNullableUtc(session.ClosedAt), session.Restaurant.TimeZone,
            available.Any(candidate => candidate.Id == session.Id)));
    }

    /// <summary>Menyu dəyişsə də saxlanılmış məhsul/qiymət nüsxələrini və faktiki mərhələ vaxtlarını göstərir; daxili qeydləri və əməkdaş məlumatlarını çıxarmır.</summary>
    public static IQueryable<CustomerSessionOrderResponse> ProjectOrders(IQueryable<Domain.Entities.Order> query)
    {
        var cancellable = query.Where(OrderCancellationPolicy.Cancellable);
        var requestable = query.Where(OrderCancellationRequestPolicy.Eligible).Where(order => order.CancellationRequest == null);
        return query.Select(order => new CustomerSessionOrderResponse(order.Id, order.RestaurantId, order.TableId,
            order.TableSessionId!.Value, order.ReservationId, order.StatusId, AsUtc(order.OpenedAt),
            AsNullableUtc(order.SentToKitchenAt), AsNullableUtc(order.AcceptedAt), AsNullableUtc(order.PreparingAt),
            AsNullableUtc(order.ReadyAt), AsNullableUtc(order.ServedAt), AsNullableUtc(order.ClosedAt),
            order.OrderItems.Where(line => !line.IsDeleted).Sum(line => line.LineTotal),
            order.OrderItems.Where(line => !line.IsDeleted).OrderBy(line => line.Id)
                .Select(line => new CustomerOrderLineResponse(line.Id, line.ItemId, line.NameSnapshot,
                    line.Quantity, line.UnitPriceSnapshot, line.LineTotal, line.CancelledQuantity)).ToList(),
            cancellable.Any(candidate => candidate.Id == order.Id), AsNullableUtc(order.CancelledAt), order.CancellationReason,
            requestable.Any(candidate => candidate.Id == order.Id), order.CancellationRequest == null ? null :
                new OrderCancellationRequestResponse(order.CancellationRequest.Id, (int)order.CancellationRequest.StatusId,
                    order.CancellationRequest.Reason, AsUtc(order.CancellationRequest.RequestedAt),
                    AsNullableUtc(order.CancellationRequest.ForwardedAt), AsNullableUtc(order.CancellationRequest.ResolvedAt),
                    order.CancellationRequest.StatusId == Domain.Enums.OrderCancellationRequestStatus.Expired ? null : order.CancellationRequest.DecisionReason,
                    order.CancellationRequest.IngredientsUnused, AsNullableUtc(order.CancellationRequest.StockReturnedAt), order.CancellationRequest.StockReturnMode,
                    OrderCancellationRequestMapper.SelectedItems(order.CancellationRequest.SelectedItemsJson))));
    }

    /// <summary>Ləğvdən sonra yalnız icazəsi yoxlanmış müştəri cavabını yaradır; daxili qeyd və əməkdaş ID-si çıxarmır.</summary>
    public static CustomerSessionOrderResponse Map(Domain.Entities.Order order)
        => new(order.Id, order.RestaurantId, order.TableId, order.TableSessionId!.Value, order.ReservationId,
            order.StatusId, AsUtc(order.OpenedAt), AsNullableUtc(order.SentToKitchenAt), AsNullableUtc(order.AcceptedAt),
            AsNullableUtc(order.PreparingAt), AsNullableUtc(order.ReadyAt), AsNullableUtc(order.ServedAt),
            AsNullableUtc(order.ClosedAt), order.OrderItems.Where(line => !line.IsDeleted).Sum(line => line.LineTotal),
            order.OrderItems.Where(line => !line.IsDeleted).OrderBy(line => line.Id).Select(line =>
                new CustomerOrderLineResponse(line.Id, line.ItemId, line.NameSnapshot, line.Quantity,
                    line.UnitPriceSnapshot, line.LineTotal, line.CancelledQuantity)).ToList(), OrderCancellationPolicy.CanCancel(order), AsNullableUtc(order.CancelledAt), order.CancellationReason,
            OrderCancellationRequestPolicy.CanRequest(order), OrderCancellationRequestMapper.Map(order.CancellationRequest));
}
