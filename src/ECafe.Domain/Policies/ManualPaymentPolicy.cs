using System.Globalization;
using System.Text.RegularExpressions;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Domain.Policies;

public static partial class ManualPaymentPolicy
{
    public const int CashMethodId = (int)StatusType.PaymentMethod * 1000 + 1;
    public const int CardMethodId = (int)StatusType.PaymentMethod * 1000 + 2;
    /// <summary>Mövcud payment numeric(10,2) həddində dəqiq qəpik məbləğini qəbul edir; yuvarlaqlaşdırmır.</summary>
    public static decimal ParseAmount(string? value)
        => value is not null && MoneyPattern().IsMatch(value) &&
            decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount : throw new BusinessRuleException(ErrorCode.ManualPaymentInvalid);

    /// <summary>Nağd və POS hissələrinin faktiki təsdiqini və canlı hesabın qalan borcunu yoxlayır.</summary>
    public static void Validate(TableSessionBill bill, string fingerprint, decimal expectedRemaining,
        decimal cash, decimal card, decimal? received, bool cashConfirmed, bool cardConfirmed)
    {
        if (bill.Fingerprint != fingerprint || bill.RemainingAmount != expectedRemaining)
            throw new BusinessRuleException(ErrorCode.ManualPaymentChanged);
        if (!bill.IsOpen || bill.RequiresReview || bill.HasUnservedOrders || bill.HasBlockingSettlementPayment ||
            cash < 0 || card < 0 || cash + card <= 0 || cash + card > bill.RemainingAmount ||
            cash > 0 && (!cashConfirmed || !received.HasValue || received < cash) ||
            cash == 0 && (received.HasValue || cashConfirmed) || card > 0 && !cardConfirmed || card == 0 && cardConfirmed)
            throw new BusinessRuleException(ErrorCode.ManualPaymentInvalid);
    }

    /// <summary>Əl ilə qeydə alınmış pulu provayder təsdiqi kimi təqdim etmədən eyni hesabdan çıxmağa icazə verir.</summary>
    public static bool IsRecorded(Payment payment)
        => !payment.IsDeleted && payment.IsManual && payment.ManualRequestId is { } request && request != Guid.Empty &&
            payment.Amount > 0 && payment.PaidAt.HasValue && !payment.RequiresRefund && payment.RefundedAt == null &&
            payment.CurrencyCode == TableSessionBillingPolicy.Currency &&
            payment.PaymentStatusId == StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Paid) &&
            payment.TableSessionId.HasValue && payment.CreatedByUserId.HasValue &&
            payment.ReservationId == null && payment.OrderId == null && payment.ProviderName == null && payment.ProviderRef == null &&
            payment.PaymentMethodId is CashMethodId or CardMethodId &&
            (payment.PaymentMethodId == CashMethodId ? payment.CashReceivedAmount >= payment.Amount : payment.CashReceivedAmount == null);

    /// <summary>Təsdiqlənmiş test daxilolmasını və tətbiq edilmiş test depozitini fiziki puldan ayırır.</summary>
    public static bool HasTestFunds(TableSession session, decimal depositCredit)
        => session.Payments.Any(payment => !payment.IsDeleted && payment.IsTest && payment.PaidAt.HasValue &&
            payment.TableSessionId == session.Id && payment.RestaurantId == session.RestaurantId && payment.Amount > 0 &&
            payment.PaymentStatusId == StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Paid) &&
            payment.RefundedAt == null && !payment.RequiresRefund) ||
            depositCredit > 0 && session.Reservation is { } reservation && ReservationDepositPolicy.GetConfirmedPayment(reservation)?.IsTest == true;

    /// <summary>API pul məbləğini itkisiz və sabit qəpik formatında verir.</summary>
    public static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>İki kəsrli məbləğ və mövcud DB tam hissə həddini tətbiq edir.</summary>
    [GeneratedRegex(@"\A[0-9]{1,8}(?:\.[0-9]{1,2})?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex MoneyPattern();
}
