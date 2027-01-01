using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;

namespace ECafe.Application.Mappings;

public static class DashboardReportResponseMapper
{
    /// <summary>Repository snapshot-ını yalnız seçilmiş hesabatın məlumatları ilə API cavabına çevirir; bütün yekunlar səhifədən deyil tam filtrdən gəlir.</summary>
    public static DashboardReportResponse Map(RoleCode role, DashboardReportRequest request, DashboardPeriod period,
        DateTime nowUtc, DashboardReportKind kind, DashboardReportData data, bool export, bool hasExplicitWindow = false)
        => new(request.Kind, nowUtc, period.TimeZone, period.From, period.To, request.PaymentMode,
            data.OperationalMetrics ?? DashboardReportMetricMapper.Map(kind, role, data.Totals), data.Orders, data.Reservations, data.Payments,
            export ? 1 : request.PageIndex, export ? DashboardReportPolicy.ExportLimit : DashboardReportPolicy.PageSize, data.Totals.RowCount,
            data.Detail, request.DayStartHour ?? 0) {
                EffectiveWindow = period.IsPackageRestricted || hasExplicitWindow ? new(period.StartUtc, period.EndUtc) : null,
                Months = period.IsPackageRestricted || hasExplicitWindow ? MapMonthCoverage(data.Months, period, request.DayStartHour ?? 0) : data.Months,
                ProductRanks = data.ProductRanks,
                ProductView = kind == DashboardReportKind.ProductSales ? request.ProductView : null };

    /// <summary>İllik ay bölgüsündə effektiv aralıqdan kənar ayları sıfır satış kimi göstərmir.</summary>
    private static IReadOnlyList<DashboardReportMonth>? MapMonthCoverage(IReadOnlyList<DashboardReportMonth>? months,
        DashboardPeriod period, int dayStartHour)
        => months?.Select(month =>
        {
            var first = new DateOnly(period.From.Year, month.Month, 1);
            var start = SettlementReportPeriodPolicy.Boundary(first, dayStartHour, period.TimeZone);
            var end = SettlementReportPeriodPolicy.Boundary(first.AddMonths(1), dayStartHour, period.TimeZone);
            if (end <= period.StartUtc || start >= period.EndUtc)
                return month with { Quantity = null, Amount = null, Incomplete = false, Coverage = "outside-window" };
            return month with { Coverage = start >= period.StartUtc && end <= period.EndUtc ? "full" : "partial" };
        }).ToArray();
}
