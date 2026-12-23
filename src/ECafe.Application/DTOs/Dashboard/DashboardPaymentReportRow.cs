namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardPaymentReportRow(int Id, string Event, int RestaurantId, string RestaurantName,
    DateTime OccurredAtUtc, decimal Amount, string Purpose, int? ReservationId, int? TableSessionId,
    int StatusId, bool IsTest)
{
    public int? PaymentMethodId { get; init; }
    public int? RecordedByUserId { get; init; }
    public IReadOnlyList<int>? SalesWaiterUserIds { get; init; }
}
