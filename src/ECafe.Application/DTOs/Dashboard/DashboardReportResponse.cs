using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardReportResponse(string Kind, DateTime GeneratedAtUtc, string TimeZone, DateOnly From, DateOnly To,
    string PaymentMode, IReadOnlyList<DashboardMetric> Metrics, IReadOnlyList<DashboardOrderReportRow> Orders,
    IReadOnlyList<DashboardReservationReportRow> Reservations, IReadOnlyList<DashboardPaymentReportRow> Payments,
    int PageIndex, int PageSize, int TotalRows, DashboardReportDetail? Detail = null, int DayStartHour = 0)
{
    public IReadOnlyList<DashboardReportMonth>? Months { get; init; }
    public DashboardFinanceFilterOptions? FilterOptions { get; init; }
    public DashboardProductRanks? ProductRanks { get; init; }
    public string? ProductView { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DashboardReportWindow? EffectiveWindow { get; init; }
}
