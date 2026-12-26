using ECafe.Domain.Enums;

namespace ECafe.Domain.Policies;

public sealed record DashboardReportDefinition(DashboardReportKind Kind, string Code, bool UsesPaymentMode, bool AllowsManager,
    DashboardReportProfile Profile = DashboardReportProfile.Standard)
{
    public bool RequiresFinanceQuery => Profile is not (DashboardReportProfile.Standard or DashboardReportProfile.PaymentReceipts);
    public bool SupportsReceiptFilters => Profile is DashboardReportProfile.PaymentReceipts or DashboardReportProfile.Sales or DashboardReportProfile.SalesCorrections;
    public bool SupportsWaiterFilter => SupportsReceiptFilters || Profile == DashboardReportProfile.WaiterCommission;
    public bool RequiresRealPayments => Profile is DashboardReportProfile.WaiterCommission or DashboardReportProfile.SalesCorrections;
    public bool SupportsSourceDrilldown => Profile is DashboardReportProfile.Sales or DashboardReportProfile.SalesCorrections;
    public bool SupportsItemDrilldown => Profile == DashboardReportProfile.Sales;
}
