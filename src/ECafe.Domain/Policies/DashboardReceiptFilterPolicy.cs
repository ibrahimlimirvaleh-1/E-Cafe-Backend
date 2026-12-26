using ECafe.Domain.Enums;

namespace ECafe.Domain.Policies;

public static class DashboardReceiptFilterPolicy
{
    public static IReadOnlyList<int> PaymentMethodIds { get; } = Array.AsReadOnly(
        Enum.GetValues<PaymentMethod>().Select(method => StatusIds.Build(StatusType.PaymentMethod, (int)method)).ToArray());

    /// <summary>Parametr verildikdə onu hesabatın qaytardığı kanonik ödəniş üsulları ilə yoxlayır.</summary>
    public static bool AllowsPaymentMethod(int? id) => id is not int value || PaymentMethodIds.Contains(value);
}
