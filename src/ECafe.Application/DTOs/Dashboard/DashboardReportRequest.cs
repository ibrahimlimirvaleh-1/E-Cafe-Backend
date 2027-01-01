using ECafe.Domain.Constants;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;

namespace ECafe.Application.DTOs.Dashboard;

public sealed class DashboardReportRequest : DashboardRequest
{
    public int? DayStartHour { get; set; }
    public DateTimeOffset? WindowStartUtc { get; set; }
    public DateTimeOffset? WindowEndUtc { get; set; }
    public int? TableSessionId { get; set; }
    public int? DataRestaurantId { get; set; }
    public int? OrderId { get; set; }
    public int? ItemId { get; set; }
    public string Kind { get; set; } = DashboardReportCatalog.Get(DashboardReportKind.Orders).Code;
    public int? StatusId { get; set; }
    public string PaymentEvent { get; set; } = DashboardFilterCodes.PaymentEvent.All;
    public int? PaymentMethodId { get; set; }
    public int? SalesWaiterId { get; set; }
    public int? PaymentRecorderId { get; set; }
    public string ProductView { get; set; } = DashboardFilterCodes.ProductView.Sales;
}
