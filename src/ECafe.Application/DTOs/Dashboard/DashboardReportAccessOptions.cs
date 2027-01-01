namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardReportWindow(DateTime StartUtc, DateTime EndUtc);

public sealed record DashboardReportAccessOptions(DateOnly From, DateOnly To, string TimeZone, int DayStartHour,
    IReadOnlyList<DashboardReportWindow> Windows);
