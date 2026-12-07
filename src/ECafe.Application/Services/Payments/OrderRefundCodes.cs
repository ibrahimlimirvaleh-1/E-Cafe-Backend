namespace ECafe.Application.Services.Payments;

public static class OrderRefundCodes
{
    public const string PaymentsDisabled = "paymentsDisabled";
    public const string NoPaidPayment = "noPaidPayment";
    public const string UnsupportedMethod = "unsupportedMethod";
    public const string LiveRefundUnavailable = "liveRefundUnavailable";
    public const string AllocationUnavailable = "allocationUnavailable";
    public const string PaymentReview = "paymentReview";
    public const string PendingRefund = "pendingRefund";
    public const string FullyRefunded = "fullyRefunded";
    public const string NoRefundableItems = "noRefundableItems";
}
