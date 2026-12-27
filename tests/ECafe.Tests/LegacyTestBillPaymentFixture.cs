using ECafe.Domain.Constants;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

internal static class LegacyTestBillPaymentFixture
{
    /// <summary>Banka bağlanmadan köhnə masa simulyasiyasının gözləyən qeydini yaradır.</summary>
    public static Payment Create(int restaurantId, int sessionId, decimal amount) => new()
    {
        RestaurantId = restaurantId,
        TableSessionId = sessionId,
        Amount = amount,
        IsTest = true,
        ProviderName = PaymentProviderNames.Simulation,
        ProviderRef = $"sim_pay_{Guid.NewGuid():N}",
        CheckoutKey = Guid.NewGuid().ToString(),
        BillFingerprint = new string('A', 64),
        PaymentMethodId = StatusIds.Build(StatusType.PaymentMethod, (int)PaymentMethod.Online),
        PaymentStatusId = StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Pending)
    };
}
