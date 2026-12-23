namespace ECafe.Application.DTOs.Payment;

public sealed record ManualPaymentReceipt(Guid RequestId, int TableSessionId, string CashAmount, string CardAmount,
    string? CashReceivedAmount, string ChangeAmount, string RecordedAmount, string RemainingAmount,
    DateTime RecordedAtUtc, IReadOnlyList<int> PaymentIds);
