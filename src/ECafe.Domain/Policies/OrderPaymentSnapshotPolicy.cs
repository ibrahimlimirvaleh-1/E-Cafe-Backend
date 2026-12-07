using System.Text.Json;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Domain.Policies;



public static class OrderPaymentSnapshotPolicy
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Ilk tam masa odenisinin faktiki setir qiymetlerini dondurur; depozit ve evvelki odenisin bolgusunu texmin etmir.</summary>
    public static string? Capture(TableSession session, TableSessionBill bill)
    {
        if (bill.DepositCreditAmount != 0 || bill.PaidAmount != 0 || bill.RemainingAmount != bill.TotalAmount) return null;
        var lines = session.Orders.Where(order => !order.IsDeleted && order.StatusId != StatusIds.Build(StatusType.Order, (int)OrderStatus.Cancelled) &&
                order.StatusId != StatusIds.Build(StatusType.Order, (int)OrderStatus.PendingWaiterConfirmation))
            .OrderBy(order => order.Id).SelectMany(order => order.OrderItems.Where(line => !line.IsDeleted && line.Quantity > line.CancelledQuantity)
                .OrderBy(line => line.Id).Select(line => new PaidOrderLine(order.Id, line.Id, line.NameSnapshot,
                    line.Quantity - line.CancelledQuantity, line.UnitPriceSnapshot, line.LineTotal))).ToList();
        return lines.Count > 0 && lines.Sum(line => line.Amount) == bill.RemainingAmount
            ? JsonSerializer.Serialize(lines, JsonOptions) : null;
    }

    /// <summary>Yalniz odenisin meblegine tam uygun, benzersiz ve musbet sayli snapshotu qebul edir; cari menyu qiymetine muraciet etmir.</summary>
    public static IReadOnlyList<PaidOrderLine>? Read(Payment payment)
    {
        if (string.IsNullOrWhiteSpace(payment.OrderLineSnapshotJson) || payment.OrderLineSnapshotJson.Length > 2_000_000) return null;
        try
        {
            var lines = JsonSerializer.Deserialize<List<PaidOrderLine>>(payment.OrderLineSnapshotJson, JsonOptions);
            if (lines is null || lines.Count == 0 || lines.Any(line => line is null || line.OrderId <= 0 || line.OrderItemId <= 0 || line.Quantity <= 0 ||
                string.IsNullOrWhiteSpace(line.Name) || line.UnitAmount < 0 || decimal.Round(line.UnitAmount, 2) != line.UnitAmount ||
                line.Amount != line.UnitAmount * line.Quantity) || lines.Select(line => line.OrderItemId).Distinct().Count() != lines.Count ||
                lines.Sum(line => line.Amount) != payment.Amount) return null;
            return lines;
        }
        catch (Exception exception) when (exception is JsonException or OverflowException or ArgumentException) { return null; }
    }
}
