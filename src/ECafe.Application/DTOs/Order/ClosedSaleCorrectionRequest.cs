using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Order;

public sealed record ClosedSaleCorrectionRequest(
    [property: JsonRequired] Guid RequestId,
    [property: JsonRequired] int OrderItemId,
    [property: JsonRequired] int Quantity,
    [property: JsonRequired] int ExpectedRemainingQuantity,
    [property: JsonRequired] string Kind,
    [property: JsonRequired] string Reason);
