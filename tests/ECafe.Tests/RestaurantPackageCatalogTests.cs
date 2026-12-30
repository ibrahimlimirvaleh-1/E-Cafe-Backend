using ECafe.Application.Common.Exceptions;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class RestaurantPackageCatalogTests
{
    [Fact]
    public void KitchenRequiresOrdersAndUnknownOrDuplicateModulesAreRejected()
    {
        Assert.Equal(PackageModule.None, PackageModulePolicy.Parse([]));
        Assert.Equal(new[] { "orders", "kitchen", "reports" }, PackageModulePolicy.Codes(
            PackageModulePolicy.Parse(["reports", "kitchen", "orders"])));
        foreach (var input in new[] { new[] { "kitchen" }, new[] { "orders", "orders" }, new[] { "inventory" } })
            Assert.Equal(ErrorCode.PackageInvalidModules, Assert.Throws<BadRequestException>(() => PackageModulePolicy.Parse(input)).Code);
    }

    [Fact]
    public void ReportWindowNarrowsToTheSameRestaurantDayAndDoesNotBridgeGaps()
    {
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(31);
        var period = new DashboardPeriod(new(2026, 12, 1), new(2026, 12, 31), "Asia/Baku", start, end, start.AddDays(-31), start);
        var cut = start.AddDays(17);
        var effective = PackageReportPeriodAccess.Intersect(period, 8, [(start.AddDays(-1), cut)]);
        Assert.Equal(start, effective.StartUtc);
        Assert.Equal(cut, effective.EndUtc);
        Assert.Equal(new DateOnly(2026, 12, 17), effective.To);
        Assert.Equal(ErrorCode.PackageReportPeriodsSeparated, Assert.Throws<BadRequestException>(() =>
            PackageReportPeriodAccess.Intersect(period, 0, [(start, cut), (cut.AddDays(1), end)])).Code);
        Assert.Equal(ErrorCode.PackageModuleUnavailable, Assert.Throws<ForbiddenException>(() =>
            PackageReportPeriodAccess.Intersect(period, 0, [(end, end.AddDays(1))])).Code);
    }
}
