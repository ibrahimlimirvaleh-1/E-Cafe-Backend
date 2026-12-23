namespace ECafe.Application.DTOs.Payment;

public sealed record ManualPaymentRow(int Id, string Method, string Amount, string? CashReceivedAmount,
    string ChangeAmount, int RecordedByUserId, DateTime RecordedAtUtc);
