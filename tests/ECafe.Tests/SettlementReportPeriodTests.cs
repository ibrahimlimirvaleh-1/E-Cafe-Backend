using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class SettlementReportPeriodTests
{
    [Fact]
    public void LeapYearAndQuarterUseRestaurantCalendarAndExistingDayStart()
    {
        var now = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        var year = SettlementReportPeriodPolicy.Resolve("year", new(2024, 1, 1), new(2024, 12, 31), "Asia/Baku", now, 4);
        Assert.Equal(366, year.Days);
        Assert.Equal(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), year.StartUtc);
        var quarter = SettlementReportPeriodPolicy.Resolve("quarter", null, null, "America/Los_Angeles", now, 0);
        Assert.Equal(new DateOnly(2026, 10, 1), quarter.From);
        Assert.Equal(new DateOnly(2026, 12, 31), quarter.To);
        Assert.Equal(new DateTime(2026, 10, 1, 7, 0, 0, DateTimeKind.Utc), quarter.StartUtc);
        Assert.Equal(new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc), quarter.EndUtc);
        Assert.Throws<BadRequestException>(() => SettlementReportPeriodPolicy.Resolve("year", new(2024, 1, 2), null, "Asia/Baku", now, 0));
    }

    [Theory]
    [InlineData("sales")]
    [InlineData("purchases")]
    [InlineData("production")]
    [InlineData("product-sales")]
    public void NewFinancialKindsDoNotGrantManagerAccess(string kind)
    {
        Assert.Throws<ForbiddenException>(() => DashboardReportPolicy.Resolve(RoleCode.Manager, kind, null, "all"));
        DashboardReportPolicy.Resolve(RoleCode.Owner, kind, null, "all");
        DashboardReportPolicy.Resolve(RoleCode.SuperAdmin, kind, null, "all");
    }
}
