using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.Dashboard.Concrete;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class PackageReportWindowTests
{
    [Fact]
    public void ReportAccessReturnsAllSameDayWindowsAndMergesOnlyTouchingOrOverlappingTerms()
    {
        var start = new DateTime(2027, 1, 1, 4, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2027, 1, 1);
        var period = new DashboardPeriod(day, day, "Asia/Baku", start, start.AddDays(1), start.AddDays(-1), start);
        var blocked = Assert.Throws<BadRequestException>(() => PackageReportPeriodAccess.Intersect(period, 8,
        [
            (start.AddHours(4), start.AddHours(5)),
            (start.AddHours(1), start.AddHours(2)),
            (start.AddHours(-1), start.AddHours(1)),
            (start.AddMinutes(30), start.AddHours(1)),
            (start.AddHours(9), start.AddDays(2))
        ]));
        Assert.Equal(ErrorCode.PackageReportPeriodsSeparated, blocked.Code);
        var options = Assert.IsType<DashboardReportAccessOptions>(blocked.Parameters);
        Assert.Equal(day, options.From);
        Assert.Equal(day, options.To);
        Assert.Equal(8, options.DayStartHour);
        Assert.Equal(new[]
        {
            new DashboardReportWindow(start, start.AddHours(2)),
            new DashboardReportWindow(start.AddHours(4), start.AddHours(5)),
            new DashboardReportWindow(start.AddHours(9), start.AddDays(1))
        }, options.Windows);
        var contiguous = PackageReportPeriodAccess.Intersect(period, 8,
            [(start, start.AddHours(1)), (start.AddHours(1), start.AddHours(2))]);
        Assert.True(contiguous.IsPackageRestricted);
        Assert.Equal(start, contiguous.StartUtc);
        Assert.Equal(start.AddHours(2), contiguous.EndUtc);
        Assert.Equal(contiguous.StartUtc, contiguous.PreviousEndUtc);
        Assert.Equal(contiguous.From, contiguous.To);
    }

    [Theory]
    [InlineData(false, "denied")]
    [InlineData(true, "denied")]
    [InlineData(false, "restricted")]
    [InlineData(true, "restricted")]
    [InlineData(false, "unchanged")]
    [InlineData(true, "unchanged")]
    public async Task PackageReportWindowRechecksInitialLegacyScopeBeforeReportOrCsv(bool export, string afterRead)
    {
        var rowsRead = false;
        var service = CreateReportManager(
            (period, hour) => !rowsRead ? period : afterRead switch
            {
                "denied" => PackageReportPeriodAccess.Intersect(period, hour, []),
                "restricted" => PackageReportPeriodAccess.Intersect(period, hour, [(period.StartUtc, period.EndUtc)]),
                _ => period
            },
            () => rowsRead = true, out var entitlement);
        var request = new DashboardReportRequest { RestaurantId = 1, Kind = "orders" };
        var read = export ? (Func<Task>)(() => service.ExportAsync(RoleCode.Owner, request, default))
            : () => service.GetAsync(RoleCode.Owner, request, default);

        if (afterRead == "unchanged")
            await read();
        else
            Assert.Equal(ErrorCode.PackageModuleUnavailable, (await Assert.ThrowsAsync<ForbiddenException>(read)).Code);
        Assert.True(rowsRead);
        entitlement.Verify(value => value.ConstrainAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(),
            It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackageReportWindowRecheckReturnsOriginalCalendarForNewGapInsideSelection(bool export)
    {
        var year = new DateOnly(2027, 1, 1);
        var start = new DateTime(2027, 2, 1, 4, 0, 0, DateTimeKind.Utc);
        var end = start.AddMonths(1);
        var gap = start.AddDays(2).AddTicks(1_234_560);
        var resume = gap.AddHours(1);
        var rowsRead = false;
        var service = CreateReportManager(
            (period, hour) => PackageReportPeriodAccess.Intersect(period, hour, rowsRead
                ? [(start.AddDays(-1), gap), (resume, end.AddDays(1))]
                : [(start.AddDays(-1), end.AddDays(1))]),
            () => rowsRead = true, out _);
        var request = new DashboardReportRequest { RestaurantId = 1, Kind = "orders", Period = "year",
            From = year, To = year.AddYears(1).AddDays(-1), WindowStartUtc = start, WindowEndUtc = end, DayStartHour = 8 };

        var failure = await Assert.ThrowsAsync<BadRequestException>(async () =>
        {
            if (export) await service.ExportAsync(RoleCode.Owner, request, default);
            else await service.GetAsync(RoleCode.Owner, request, default);
        });
        Assert.True(rowsRead);
        Assert.Equal(ErrorCode.PackageReportPeriodsSeparated, failure.Code);
        var access = Assert.IsType<DashboardReportAccessOptions>(failure.Parameters);
        Assert.Equal(request.From, access.From);
        Assert.Equal(request.To, access.To);
        Assert.Equal("Asia/Baku", access.TimeZone);
        Assert.Equal(8, access.DayStartHour);
        Assert.Equal(new[] { new DashboardReportWindow(start, gap), new DashboardReportWindow(resume, end) }, access.Windows);
    }

    [Fact]
    public async Task PackageReportWindowPreservesSelectedDaysForUnchangedLegacyScope()
    {
        var year = new DateOnly(2027, 1, 1);
        var start = new DateTime(2027, 2, 1, 4, 0, 0, DateTimeKind.Utc);
        var end = start.AddDays(1);
        var service = CreateReportManager((period, _) => period, () => { }, out _);
        var report = await service.GetAsync(RoleCode.Owner, new DashboardReportRequest { RestaurantId = 1, Kind = "orders", Period = "year",
            From = year, To = year.AddYears(1).AddDays(-1), WindowStartUtc = start, WindowEndUtc = end, DayStartHour = 8 }, default);

        Assert.Equal(new DashboardReportWindow(start, end), report.EffectiveWindow);
        Assert.Equal(new DateOnly(2027, 2, 1), report.From);
        Assert.Equal(report.From, report.To);
    }

    /// <summary>Məlumat oxunarkən paket hüququnun dəyişməsini dəqiq anda sınaqdan keçirmək üçün servisi qurur.</summary>
    private static DashboardReportManager CreateReportManager(Func<DashboardPeriod, int, DashboardPeriod> constrain, Action readRows,
        out Mock<IPackageReportPeriodAccess> entitlement)
    {
        var assignment = new Mock<IDashboardRepository>();
        assignment.Setup(value => value.ResolveAccessAsync(It.IsAny<DashboardScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DashboardAccess([], false, "Asia/Baku"));
        var reports = new Mock<IDashboardReportRepository>();
        reports.Setup(value => value.GetReportAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(), It.IsAny<DashboardReportKind>(),
                It.IsAny<int?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                readRows();
                return new DashboardReportData(new() { RowCount = 1, ConfirmedAmount = 70 }, [], [], []);
            });
        entitlement = new Mock<IPackageReportPeriodAccess>();
        entitlement.Setup(value => value.ConstrainAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(),
                It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns((DashboardScope _, DashboardPeriod period, int hour, CancellationToken _) => Task.FromResult(constrain(period, hour)));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("userId", "2"), new Claim(ClaimTypes.Role, ((int)RoleCode.Owner).ToString())], "test"))
        };
        return new DashboardReportManager(Mock.Of<IHttpContextAccessor>(value => value.HttpContext == http), Mock.Of<IMapper>(),
            new ConfigurationBuilder().Build(), assignment.Object, reports.Object, TimeProvider.System, entitlement.Object);
    }
}
