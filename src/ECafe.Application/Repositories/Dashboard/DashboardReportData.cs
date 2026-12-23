using ECafe.Application.DTOs.Dashboard;

namespace ECafe.Application.Repositories.Dashboard;

public sealed record DashboardReportData(DashboardReportTotals Totals, IReadOnlyList<DashboardOrderReportRow> Orders,
    IReadOnlyList<DashboardReservationReportRow> Reservations, IReadOnlyList<DashboardPaymentReportRow> Payments,
    DashboardReportDetail? Detail = null, IReadOnlyList<DashboardMetric>? OperationalMetrics = null)
{
    public IReadOnlyList<DashboardReportMonth>? Months { get; init; }
    public DashboardProductRanks? ProductRanks { get; init; }
}
