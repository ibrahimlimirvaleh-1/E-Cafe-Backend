using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;

namespace ECafe.Domain.Policies;




public static class OrderRefundPolicy
{
    /// <summary>Nəticəsi bilinməyən əməliyyatı da rezerv sayır; yalnız qəti uğursuzluq limiti azad edir.</summary>
    public static bool IsActive(OrderRefundState state) => state is OrderRefundState.Pending or OrderRefundState.Unknown;

    /// <summary>İlkin ödənişi dəyişmədən yalnız uğurlu refundu netdən, gözləyən məbləği isə mövcud limitdən çıxır.</summary>
    public static OrderRefundBalance Balance(Payment payment, IReadOnlyList<OrderRefund> ledger)
    {
        var rows = ledger.Where(row => row.SourcePaymentId == payment.Id).ToList();
        if (rows.Any(row => row.RestaurantId != payment.RestaurantId || row.TableSessionId != payment.TableSessionId || row.Amount <= 0 ||
            !Enum.IsDefined(row.State) || row.CurrencyCode != payment.CurrencyCode || row.IsTest != payment.IsTest))
            throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        var completed = rows.Where(row => row.State == OrderRefundState.Succeeded).Sum(row => row.Amount);
        var reserved = rows.Where(row => IsActive(row.State)).Sum(row => row.Amount);
        if (completed + reserved > payment.Amount) throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        return new(completed, reserved, payment.Amount - completed, payment.Amount - completed - reserved);
    }

    /// <summary>Refund sayını cancelledQuantity-dən deyil, həmin ilkin ödənişin ayrıca maliyyə tarixçəsindən hesablayır.</summary>
    public static IReadOnlyList<RefundableOrderLine> Lines(Payment payment, IReadOnlyList<PaidOrderLine> snapshot,
        IReadOnlyList<OrderRefund> ledger)
    {
        var rows = ledger.Where(row => row.SourcePaymentId == payment.Id && row.State != OrderRefundState.Failed).ToList();
        foreach (var refund in rows)
        {
            if (refund.Lines.Count == 0 || refund.Lines.Sum(line => line.Amount) != refund.Amount ||
                refund.Lines.Select(line => line.OrderItemId).Distinct().Count() != refund.Lines.Count ||
                refund.Lines.Any(line => line.Quantity <= 0 || !snapshot.Any(paid => paid.OrderId == refund.OrderId &&
                    paid.OrderItemId == line.OrderItemId && line.Amount == line.Quantity * paid.UnitAmount)))
                throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
        }
        return snapshot.Select(paid =>
        {
            var completed = rows.Where(row => row.State == OrderRefundState.Succeeded).SelectMany(row => row.Lines)
                .Where(line => line.OrderItemId == paid.OrderItemId).Sum(line => line.Quantity);
            var reserved = rows.Where(row => IsActive(row.State)).SelectMany(row => row.Lines)
                .Where(line => line.OrderItemId == paid.OrderItemId).Sum(line => line.Quantity);
            if (completed + reserved > paid.Quantity) throw new BusinessRuleException(ErrorCode.OrderRefundUnavailable);
            return new RefundableOrderLine(paid, completed, reserved, paid.UnitAmount > 0 ? paid.Quantity - completed - reserved : 0);
        }).ToList();
    }

}
