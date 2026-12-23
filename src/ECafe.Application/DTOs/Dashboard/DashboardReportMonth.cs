namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardReportMonth(int Month, int? Quantity, decimal? Amount, bool Incomplete);
