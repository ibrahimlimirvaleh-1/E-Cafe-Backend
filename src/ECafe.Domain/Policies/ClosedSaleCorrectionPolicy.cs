using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;

namespace ECafe.Domain.Policies;

public static class ClosedSaleCorrectionPolicy
{
    public const string WrongSale = "wrong-sale";
    public const string DuplicateSale = "duplicate-sale";
    public const int MaximumReasonLength = 500;

    /// <summary>Yalnız uçot səhvi və ya təkrarı üçün məcburi səbəbi yoxlayır; pul qaytarılması növü qəbul edilmir.</summary>
    public static string Validate(Guid requestId, string? kind, string? reason, int quantity, int expectedRemaining)
    {
        var normalized = reason?.Trim();
        if (requestId == Guid.Empty || kind is not (WrongSale or DuplicateSale) ||
            normalized == null || normalized.Length is < 1 or > MaximumReasonLength || normalized.Any(char.IsControl) ||
            quantity <= 0 || expectedRemaining < quantity)
            throw new BadRequestException(ErrorCode.ClosedSaleCorrectionInvalid);
        return normalized;
    }

    /// <summary>Yalnız təqdimat vaxtı saxlanmış məbləğə uyğun, sonradan dəyişməmiş satış sayını qaytarır.</summary>
    public static int OriginalQuantity(OrderItem line)
    {
        var net = line.Quantity - line.CancelledQuantity;
        return net > 0 && line.CancelledQuantity >= 0 && line.UnitPriceSnapshot > 0 &&
            line.CommissionBasisAtServing == line.UnitPriceSnapshot * net && line.LineTotal == line.CommissionBasisAtServing
            ? net : 0;
    }

    /// <summary>Saxlanmış qiymət və faizlə fərqi hesablayır; köhnə pəncərədən və ya ikinci tabdan gələn düzəlişi rədd edir.</summary>
    public static (decimal Sales, decimal Commission) Calculate(OrderItem line, decimal historicalRate,
        int corrected, int expectedRemaining, int quantity)
    {
        var remaining = OriginalQuantity(line) - corrected;
        if (!ServiceCommissionPolicy.IsValidRate(historicalRate) || corrected < 0 || remaining != expectedRemaining ||
            quantity <= 0 || quantity > remaining)
            throw new BusinessRuleException(ErrorCode.ClosedSaleCorrectionChanged);
        var sales = line.UnitPriceSnapshot * quantity;
        return (sales, sales * historicalRate * ServiceCommissionPolicy.PercentToRate);
    }
}
