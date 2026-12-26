namespace ECafe.Application.DTOs.Order;

public sealed record ClosedSaleCorrectionContext(int RestaurantId, int OrderId, int? TableSessionId,
    bool CanRecord, IReadOnlyList<ClosedSaleCorrectionLine> Lines);
