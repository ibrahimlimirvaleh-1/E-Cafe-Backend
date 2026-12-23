using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Payment;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RecordManualPaymentRequest(
    [property: JsonRequired] Guid RequestId,
    [property: JsonRequired] string BillFingerprint,
    [property: JsonRequired] string ExpectedRemainingAmount,
    [property: JsonRequired] string CashAmount,
    [property: JsonRequired] string CardAmount,
    [property: JsonRequired] string? CashReceivedAmount,
    [property: JsonRequired] bool CashConfirmed,
    [property: JsonRequired] bool CardConfirmed);
