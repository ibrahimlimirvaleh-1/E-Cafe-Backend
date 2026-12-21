using System.Text.Json;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Domain.Policies;

public sealed record OrderItemCancellationQuantity(int OrderItemId, int Quantity);
public sealed record OrderItemCancellationSelection(int OrderItemId, int Quantity, int PreviousCancelledQuantity,
    int OriginalQuantity, string Name, decimal UnitPrice);

public static class OrderItemCancellationPolicy
{
    public const int MaximumLines = 100;

    /// <summary>Yalnız məhsul üzrə ləğvdə boş səbəbi vahid boş mətnə çevirir; yazılmış səbəbin mövcud uzunluq qaydasını saxlayır.</summary>
    public static string NormalizeReason(string? reason)
        => string.IsNullOrWhiteSpace(reason) ? "" : OrderCancellationPolicy.NormalizeReason(reason);

    /// <summary>Yalnız sifarişin öz məhsullarını və qalan miqdarını qəbul edir; qiymət və ilkin miqdarı server nüsxəsindən dondurur.</summary>
    public static IReadOnlyList<OrderItemCancellationSelection> Select(Order order, IReadOnlyList<OrderItemCancellationQuantity>? quantities)
    {
        if (quantities == null || quantities.Count is < 1 or > MaximumLines || quantities.Any(row => row == null) ||
            quantities.Select(row => row.OrderItemId).Distinct().Count() != quantities.Count) Invalid();
        var lines = order.OrderItems.Where(line => !line.IsDeleted).ToDictionary(line => line.Id);
        var result = new List<OrderItemCancellationSelection>();
        foreach (var row in quantities!.OrderBy(row => row.OrderItemId))
        {
            if (!lines.TryGetValue(row.OrderItemId, out var line) || row.Quantity <= 0 || line.OrderId != order.Id ||
                line.CancelledQuantity < 0 || row.Quantity > line.Quantity - line.CancelledQuantity ||
                line.LineTotal != decimal.Round((line.Quantity - line.CancelledQuantity) * line.UnitPriceSnapshot, 2)) Invalid();
            result.Add(new(line!.Id, row.Quantity, line.CancelledQuantity, line.Quantity, line.NameSnapshot, line.UnitPriceSnapshot));
        }
        return result;
    }

    /// <summary>Serverdə yoxlanmış seçim nüsxəsini sabit JSON kimi saxlayır; dəyişən menyu və qiymətdən asılı etmir.</summary>
    public static string Serialize(IReadOnlyList<OrderItemCancellationSelection> selection) => JsonSerializer.Serialize(selection);

    /// <summary>Saxlanmış məhsul seçimini oxuyur; köhnə tam ləğv sorğularında seçim yoxdur.</summary>
    public static IReadOnlyList<OrderItemCancellationSelection>? Read(string? json)
        => json == null ? null : JsonSerializer.Deserialize<OrderItemCancellationSelection[]>(json)
            ?? throw new BusinessRuleException(ErrorCode.OrderItemCancellationInvalid);

    /// <summary>Eyni sorğu açarına yalnız ilkin səbəb və eyni məhsul/miqdar dəsti ilə təkrar icazə verir.</summary>
    public static bool Matches(string stored, IReadOnlyList<OrderItemCancellationQuantity>? quantities)
    {
        var selected = Read(stored)!;
        return quantities != null && quantities.Count == selected.Count && quantities.All(row => row != null) &&
            quantities.Select(row => row.OrderItemId).Distinct().Count() == quantities.Count &&
            selected.All(row => quantities.Any(candidate => candidate.OrderItemId == row.OrderItemId && candidate.Quantity == row.Quantity));
    }

    /// <summary>Miqdar və hesabı bir dəfə azaldır; yalnız bütün qalan məhsullar bitdikdə sifarişi tam ləğv edir.</summary>
    public static void Apply(Order order, IReadOnlyList<OrderItemCancellationSelection> selection, int actor, DateTime now, string reason)
    {
        if (selection.Count == 0 || selection.Select(row => row.OrderItemId).Distinct().Count() != selection.Count)
            throw new BusinessRuleException(ErrorCode.OrderItemCancellationConflict);
        foreach (var selected in selection)
        {
            var line = order.OrderItems.SingleOrDefault(line => !line.IsDeleted && line.Id == selected.OrderItemId);
            if (line == null || line.Quantity != selected.OriginalQuantity || line.CancelledQuantity != selected.PreviousCancelledQuantity ||
                selected.Quantity <= 0 || selected.Quantity > line.Quantity - line.CancelledQuantity || line.UnitPriceSnapshot != selected.UnitPrice)
                throw new BusinessRuleException(ErrorCode.OrderItemCancellationConflict);
        }
        foreach (var selected in selection)
        {
            var line = order.OrderItems.Single(line => line.Id == selected.OrderItemId);
            line.CancelledQuantity += selected.Quantity;
            line.LineTotal = decimal.Round((line.Quantity - line.CancelledQuantity) * line.UnitPriceSnapshot, 2);
        }
        if (order.OrderItems.Where(line => !line.IsDeleted).All(line => line.Quantity == line.CancelledQuantity))
        {
            order.StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Cancelled);
            order.CancelledAt = now;
            order.CancelledByUserId = actor;
            order.CancellationReason = reason;
        }
    }

    /// <summary>Uyğunsuz və ya artıq məhsul miqdarını biznes xətası ilə rədd edir.</summary>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Invalid() => throw new BusinessRuleException(ErrorCode.OrderItemCancellationInvalid);
}
