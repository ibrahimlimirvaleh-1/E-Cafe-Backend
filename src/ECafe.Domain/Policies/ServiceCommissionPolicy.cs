using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Domain.Policies;

public static class ServiceCommissionPolicy
{
    public const decimal PercentToRate = 0.01m;
    public const decimal MaximumRatePercent = 100m;

    private static readonly int Served = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served);
    private static readonly int Closed = StatusIds.Build(StatusType.Order, (int)OrderStatus.Closed);

    /// <summary>İlk təqdimatda satış ofisiantını, dərəcəni və təqdim olunmuş sətirlərin məbləğini birlikdə dondurur.</summary>
    public static void CaptureServedSale(Order order, decimal? effectiveRate)
    {
        if (order.StatusId != Served || order.ServedAt == null || order.TableSessionId is not > 0 || order.WaiterUserId is not > 0 ||
            order.CommissionRatePercent.HasValue || !IsValidRate(effectiveRate))
            return;

        var lines = order.OrderItems.Where(line => !line.IsDeleted && line.Quantity > line.CancelledQuantity).ToArray();
        if (lines.Length == 0 || lines.Any(line => line.CancelledQuantity < 0 || line.LineTotal < 0 || line.CommissionBasisAtServing.HasValue))
            return;

        order.CommissionWaiterId = order.WaiterUserId;
        order.CommissionRatePercent = effectiveRate;
        foreach (var line in lines)
            line.CommissionBasisAtServing = line.LineTotal;
    }

    /// <summary>Adi bağlama yoxlamalarını qoruyur və yalnız real, uyğun hesabı bağlayan əməliyyatda faizin yaranma vaxtını qeyd edir.</summary>
    public static void AccrueAtClose(TableSession session, DateTime closedAtUtc)
    {
        var bill = TableSessionBillingPolicy.EnsureCanClose(session);
        if (!bill.IsOpen || ManualPaymentPolicy.HasTestFunds(session, bill.DepositCreditAmount)) return;

        foreach (var order in session.Orders)
        {
            if (order.IsDeleted || order.ServedAt == null ||
                (order.StatusId != Served && order.StatusId != Closed) || order.CommissionAccruedAt.HasValue ||
                order.CommissionWaiterId is not > 0 || !order.CommissionRatePercent.HasValue)
                continue;

            order.CommissionAccruedAt = closedAtUtc;
        }
    }

    /// <summary>Tarixi faiz dərəcəsini yoxlayır; açıq sıfır etibarlı, məlum olmayan dərəcə isə etibarsızdır.</summary>
    public static bool IsValidRate(decimal? rate) => rate is >= 0 and <= MaximumRatePercent;
}
