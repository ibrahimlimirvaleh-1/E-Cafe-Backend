using System.Text;
using System.Text.Json;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class ClosedSaleCorrectionContractTests
{
    [Fact]
    public void ClosedSaleCorrectionCommissionCsvPreservesFractionalCentsAndSigns()
    {
        var from = new DateOnly(2026, 12, 1);
        var until = new DateOnly(2027, 1, 1);
        var request = new DashboardReportRequest { Kind = "waiter-commission", Period = "custom" };
        var period = SettlementReportPeriodPolicy.Resolve("custom", from, until.AddDays(-1), "Asia/Baku", DateTimeOffset.UtcNow, 4);
        var data = DashboardReportDetailMapper.Map(3, "orderId:number feeAmount:currency commissionAdjustment:currency",
            [DashboardReportDetailMapper.Row("one", 1, 0.005000m, null), DashboardReportDetailMapper.Row("two", 2, 0.005000m, null),
                DashboardReportDetailMapper.Row("correction", 2, null, -0.005000m)]);
        var report = DashboardReportResponseMapper.Map(RoleCode.Owner, request, period, DateTime.UtcNow, DashboardReportKind.WaiterCommission, data, true);
        var csv = Encoding.UTF8.GetString(DashboardReportCsvMapper.Map(report).Content);
        Assert.Equal(2, csv.Split("\"0.005\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("\"-0.005\"", csv);
        Assert.DoesNotContain("0.005000", csv);
        Assert.Equal(0.01m, data.Detail!.Rows.Sum(row => row.Cells[1].Number));
    }

    [Fact]
    public void ClosedSaleCorrectionCopyAppearsInRuntimeCatalog()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("sale-correction-ui.server.json", StringComparison.Ordinal)))!;
        using var resource = JsonDocument.Parse(stream);
        var entries = new TranslationBootstrap().Snapshot.Entries;
        Assert.Equal(39, resource.RootElement.EnumerateObject().Count());
        foreach (var row in resource.RootElement.EnumerateObject())
        {
            var actual = entries[row.Name];
            TranslationPolicy.ValidateText(actual);
            Assert.Equal(row.Value.GetProperty("az").GetString(), actual.Az);
            Assert.Equal(row.Value.GetProperty("en").GetString(), actual.En);
            Assert.Equal(row.Value.GetProperty("ru").GetString(), actual.Ru);
        }
    }
}
