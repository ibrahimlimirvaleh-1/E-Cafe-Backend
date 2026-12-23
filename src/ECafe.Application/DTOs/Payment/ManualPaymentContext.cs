namespace ECafe.Application.DTOs.Payment;

public sealed record ManualPaymentContext(int RestaurantId, int TableSessionId, string CurrencyCode,
    string BillFingerprint, string TotalAmount, string DepositCreditAmount, string PaidAmount, string RemainingAmount,
    bool CanRecord, IReadOnlyList<ManualPaymentRow> Payments);
