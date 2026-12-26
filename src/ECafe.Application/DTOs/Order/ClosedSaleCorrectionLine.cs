namespace ECafe.Application.DTOs.Order;

public sealed record ClosedSaleCorrectionLine(int OrderItemId, string Product, int RemainingQuantity,
    decimal OriginalUnitPrice, decimal HistoricalCommissionRate);
