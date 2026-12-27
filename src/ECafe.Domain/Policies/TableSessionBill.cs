namespace ECafe.Domain.Policies;

public sealed record TableSessionBill(decimal TotalAmount, decimal DepositCreditAmount, decimal PaidAmount,
    decimal RemainingAmount, bool HasUnservedOrders, bool HasPendingPayment, bool HasBlockingSettlementPayment,
    bool RequiresReview, bool IsOpen, string Fingerprint);
