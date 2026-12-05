using ECafe.Application.DTOs.Order;
using ECafe.Domain.Entities;
using static ECafe.Application.Mappings.OrderMappingValues;

namespace ECafe.Application.Mappings;

public static class OrderCancellationRequestMapper
{
    /// <summary>Yalnız sorğunun səbəb və tarixçəsini çıxarır; daxili əməkdaş ID-lərini müştəri görünüşünə buraxmır.</summary>
    public static OrderCancellationRequestResponse? Map(OrderCancellationRequest? request)
        => request == null ? null : new(request.Id, (int)request.StatusId, request.Reason, AsUtc(request.RequestedAt),
            AsNullableUtc(request.ForwardedAt), AsNullableUtc(request.ResolvedAt),
            request.StatusId == Domain.Enums.OrderCancellationRequestStatus.Expired ? null : request.DecisionReason,
            request.IngredientsUnused, AsNullableUtc(request.StockReturnedAt), request.StockReturnMode, SelectedItems(request.SelectedItemsJson));

    /// <summary>Serverdə saxlanmış seçimdən yalnız məhsul adı, ID və sayını çıxarır; mətbəxə qiymət nüsxəsi və daxili məlumat vermir.</summary>
    public static IReadOnlyList<OrderCancellationItemResponse>? SelectedItems(string? json)
        => Domain.Policies.OrderItemCancellationPolicy.Read(json)?.Select(row => new OrderCancellationItemResponse(row.OrderItemId, row.Quantity, row.Name)).ToArray();
}
