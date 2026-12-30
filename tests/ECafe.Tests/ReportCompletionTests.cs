using System.Security.Claims;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.DTOs.Restaurant;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.Dashboard.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moq;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Redis;
using Microsoft.AspNetCore.Authorization;
using ECafe.Application.Services.Localization;
using Xunit;

namespace ECafe.Tests;

public sealed class ReportCompletionTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(13)]
    public void ReportDayRejectsInvalidHourWithoutMutation(int hour)
    {
        var restaurant = new Restaurant();
        Assert.Throws<BadRequestException>(() => ReportDaySettingPolicy.Apply(restaurant, hour, 1));
        Assert.Equal(0, restaurant.ReportDayStartHour);
        Assert.Equal(1, restaurant.ReportDayVersion);
    }

    [Fact]
    public void ReportDayOmissionPreservesAndStaleWriteCannotOverwrite()
    {
        var restaurant = new Restaurant();
        ReportDaySettingPolicy.Apply(restaurant, 4, 1);
        Assert.Equal(2, restaurant.ReportDayVersion);
        ReportDaySettingPolicy.Apply(restaurant, null, null);
        ReportDaySettingPolicy.Apply(restaurant, 4, 2);
        Assert.Equal(2, restaurant.ReportDayVersion);
        var error = Assert.Throws<BusinessRuleException>(() => ReportDaySettingPolicy.Apply(restaurant, 5, 1));
        Assert.Equal(ErrorCode.ReportDayChanged, error.Code);
        Assert.Equal(4, restaurant.ReportDayStartHour);
        Assert.Throws<BadRequestException>(() => ReportDaySettingPolicy.Apply(restaurant, 5, null));
        Assert.Throws<BadRequestException>(() => ReportDaySettingPolicy.Apply(restaurant, null, 2));
    }

    [Fact]
    public void ReportDayVersionHasLosslessJsonTransport()
    {
        var option = new DashboardRestaurantOption(1, "Test", null, "Asia/Baku", 4, long.MaxValue);
        Assert.Contains("\"ReportDayVersion\":\"9223372036854775807\"", JsonSerializer.Serialize(option));
        var request = JsonSerializer.Deserialize<UpdateRestaurantRequest>("{\"ReportDayStartHour\":4,\"ExpectedReportDayVersion\":\"9223372036854775807\"}");
        Assert.Equal(long.MaxValue, request!.ExpectedReportDayVersion);
    }

    [Theory]
    [InlineData("quarter")]
    [InlineData("year")]
    public async Task EveryReportAcceptsExtendedPeriodsAndStoredHour(string period)
    {
        foreach (var definition in DashboardReportCatalog.All)
        {
            var access = new Mock<IDashboardRepository>();
            access.Setup(row => row.ResolveAccessAsync(It.IsAny<DashboardScope>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new DashboardAccess([], false, "Asia/Baku", 4));
            var reports = new Mock<IDashboardReportRepository>();
            var data = new DashboardReportData(new(), [], [], [], new([], []));
            reports.Setup(row => row.GetReportAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(),
                It.IsAny<DashboardReportKind>(), It.IsAny<int?>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(data);
            reports.Setup(row => row.GetFinanceReportAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(),
                It.IsAny<DashboardReportKind>(), It.IsAny<DashboardReportRequest>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(data);
            var request = new DashboardReportRequest { Kind = definition.Code, RestaurantId = 1, Period = period };
            var result = await Manager(access.Object, reports.Object).GetAsync(RoleCode.Owner, request, default);
            Assert.Equal(4, result.DayStartHour);
            Assert.Null(request.DayStartHour);
            Assert.Equal(period == "year" ? 1 : ((result.From.Month - 1) / 3 * 3 + 1), result.From.Month);
            request.DayStartHour = 0;
            Assert.Equal(0, (await Manager(access.Object, reports.Object).GetAsync(RoleCode.Owner, request, default)).DayStartHour);
        }
    }

    [Theory]
    [InlineData("account-sales")]
    [InlineData("product-profit")]
    [InlineData("waiter-sales")]
    public void NewFinancialKindsNeverGrantManagerAccess(string kind)
        => Assert.Throws<ForbiddenException>(() => DashboardReportPolicy.Resolve(RoleCode.Manager, kind, null, "all"));

    [Fact]
    public async Task ForeignOrUnsupportedDetailFiltersNeverReachRepository()
    {
        var reports = new Mock<IDashboardReportRepository>(MockBehavior.Strict);
        var manager = Manager(Mock.Of<IDashboardRepository>(), reports.Object);
        await Assert.ThrowsAsync<BadRequestException>(() => manager.GetAsync(RoleCode.Owner,
            new() { Kind = "orders", OrderId = 1 }, default));
        await Assert.ThrowsAsync<BadRequestException>(() => manager.GetAsync(RoleCode.Owner,
            new() { Kind = "sales", OrderId = -1 }, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetAsync(RoleCode.Owner,
            new() { Kind = "sales", RestaurantId = 99, OrderId = 1 }, default));
        reports.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SaleCorrectionReceiptFiltersReachReportsButCommissionAndTestModeRejectThem()
    {
        var access = new Mock<IDashboardRepository>();
        access.Setup(row => row.ResolveAccessAsync(It.IsAny<DashboardScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DashboardAccess([], false, "Asia/Baku", 4));
        var reports = new Mock<IDashboardReportRepository>(MockBehavior.Strict);
        var data = new DashboardReportData(new(), [], [], [], new([], []));
        reports.Setup(row => row.GetFinanceReportAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(),
            DashboardReportKind.SalesCorrections,
            It.Is<DashboardReportRequest>(request => request.PaymentMethodId == 4003 && request.PaymentRecorderId == 1003 &&
                request.TableSessionId == 1 && request.DayStartHour == 4),
            true, It.IsAny<CancellationToken>())).ReturnsAsync(data);
        reports.Setup(row => row.GetFinanceFilterOptionsAsync(It.IsAny<DashboardScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DashboardFinanceFilterOptions([4003], [], []));
        var manager = Manager(access.Object, reports.Object);
        var request = new DashboardReportRequest
        {
            Kind = "sales-corrections", PaymentMethodId = 4003, PaymentRecorderId = 1003, TableSessionId = 1
        };
        await manager.ExportAsync(RoleCode.Owner, request, default);
        request.PaymentMode = "test";
        await Assert.ThrowsAsync<BadRequestException>(() => manager.GetAsync(RoleCode.Owner, request, default));
        request.PaymentMode = "real";
        request.Kind = "waiter-commission";
        request.TableSessionId = null;
        await Assert.ThrowsAsync<BadRequestException>(() => manager.GetAsync(RoleCode.Owner, request, default));
        reports.VerifyAll();
    }

    [Fact]
    public void ReportPaymentFiltersUseCanonicalMethodIds()
    {
        var methods = Enum.GetValues<PaymentMethod>()
            .Select(method => StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentMethod, (int)method)).ToArray();
        Assert.Equal(methods, DashboardReceiptFilterPolicy.PaymentMethodIds);
        Assert.All(methods, id => Assert.True(DashboardReceiptFilterPolicy.AllowsPaymentMethod(id)));
        Assert.True(DashboardReceiptFilterPolicy.AllowsPaymentMethod(null));
        Assert.False(DashboardReceiptFilterPolicy.AllowsPaymentMethod(0));
        Assert.False(DashboardReceiptFilterPolicy.AllowsPaymentMethod(StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Paid)));
    }

    [Theory]
    [InlineData(DashboardReportKind.Orders, false, false, false, false, false, false)]
    [InlineData(DashboardReportKind.Payments, false, true, true, false, false, false)]
    [InlineData(DashboardReportKind.Sales, true, true, true, false, true, true)]
    [InlineData(DashboardReportKind.AccountSales, true, true, true, false, true, true)]
    [InlineData(DashboardReportKind.ProductProfit, true, true, true, false, true, true)]
    [InlineData(DashboardReportKind.WaiterSales, true, true, true, false, true, true)]
    [InlineData(DashboardReportKind.ProductSales, true, false, false, false, false, false)]
    [InlineData(DashboardReportKind.Purchases, true, false, false, false, false, false)]
    [InlineData(DashboardReportKind.Production, true, false, false, false, false, false)]
    [InlineData(DashboardReportKind.WaiterCommission, true, false, true, true, false, false)]
    [InlineData(DashboardReportKind.SalesCorrections, true, true, true, true, true, false)]
    public void ReportProfilesPreserveExistingFilterAndDetailBoundaries(DashboardReportKind kind,
        bool finance, bool receipt, bool waiter, bool real, bool source, bool item)
    {
        var definition = DashboardReportCatalog.Get(kind);
        Assert.Equal((finance, receipt, waiter, real, source, item),
            (definition.RequiresFinanceQuery, definition.SupportsReceiptFilters, definition.SupportsWaiterFilter,
                definition.RequiresRealPayments, definition.SupportsSourceDrilldown, definition.SupportsItemDrilldown));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task ReportDayWholeRestaurantUpdateCannotCrossTenant(int role)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", "7"), new Claim(ClaimTypes.Role, role.ToString()), new Claim("restaurantId", "2")], "test")) };
        await using var fixture = new PublicRestaurantCatalogFixture(http: http);
        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.UpdateRestaurantAsync(99,
            new() { ReportDayStartHour = 4, ExpectedReportDayVersion = 1 }));
    }

    [Fact]
    public async Task ExistingEditPermissionChecksLiveRoleAndDoesNotGrantFinancialOwnerWrite()
    {
        foreach (var actualRole in new int?[] { null, 2, 3, 4, 5, 6 })
        {
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim("userId", "7"), new Claim(ClaimTypes.Role, "2")], "test")) };
            http.Request.RouteValues["restaurantId"] = "2";
            var permissions = new Mock<IPermissionCacheService>();
            permissions.Setup(row => row.GetPermissionsAsync(It.IsAny<int>())).ReturnsAsync([]);
            permissions.Setup(row => row.GetPermissionsAsync(3)).ReturnsAsync([(int)PermissionCode.EditRestaurantInfo]);
            var assignments = new Mock<IUserRestaurantAccessCache>();
            assignments.Setup(row => row.GetActiveRoleIdAsync(7, 2)).ReturnsAsync(actualRole);
            var requirement = new PermissionRequirement((int)PermissionCode.EditRestaurantInfo);
            var context = new AuthorizationHandlerContext([requirement], http.User, http);
            await new PermissionAuthorizationHandler(permissions.Object,
                Mock.Of<IHttpContextAccessor>(row => row.HttpContext == http), assignments.Object).HandleAsync(context);
            Assert.Equal(actualRole == 3, context.HasSucceeded);
        }
    }

    [Fact]
    public async Task GlobalDrilldownKeepsParentTimezoneAndSeparatesDataScope()
    {
        var access = new Mock<IDashboardRepository>();
        access.Setup(row => row.ResolveAccessAsync(It.IsAny<DashboardScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DashboardAccess([], false, "Asia/Baku"));
        var reports = new Mock<IDashboardReportRepository>();
        reports.Setup(row => row.GetFinanceReportAsync(It.Is<DashboardScope>(scope => scope.RestaurantId == null),
            It.Is<DashboardPeriod>(period => period.TimeZone == "Asia/Baku"), DashboardReportKind.Sales,
            It.Is<DashboardReportRequest>(request => request.DataRestaurantId == 77 && request.DayStartHour == 4 && request.SalesWaiterId == 9),
            false, It.IsAny<CancellationToken>())).ReturnsAsync(new DashboardReportData(new(), [], [], []));
        var result = await Manager(access.Object, reports.Object).GetAsync(RoleCode.Owner,
            new() { Kind = "sales", DataRestaurantId = 77, SalesWaiterId = 9, DayStartHour = 4 }, default);
        Assert.Equal("Asia/Baku", result.TimeZone);
        Assert.Equal(4, result.DayStartHour);
        reports.VerifyAll();
    }

    [Fact]
    public void NewUiCopyHasExactRuntimeValuesAndCompatiblePlaceholders()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("reports-160-ui.server.json", StringComparison.Ordinal)))!;
        using var document = JsonDocument.Parse(stream);
        var entries = new TranslationBootstrap().Snapshot.Entries;
        Assert.Equal(21, document.RootElement.EnumerateObject().Count());
        foreach (var expected in document.RootElement.EnumerateObject())
        {
            var actual = entries[expected.Name];
            Assert.Equal(expected.Value.GetProperty("az").GetString(), actual.Az);
            Assert.Equal(expected.Value.GetProperty("en").GetString(), actual.En);
            Assert.Equal(expected.Value.GetProperty("ru").GetString(), actual.Ru);
            TranslationPolicy.ValidateText(actual);
        }
        TranslationPolicy.ValidateText(entries["api.error.ReportDayChanged"]);
    }

    /// <summary>Hesabat xidmətinin seçilmiş restoran ayarını və canlı access yoxlamasını DB yazısı olmadan sınayır.</summary>
    private static DashboardReportManager Manager(IDashboardRepository access, IDashboardReportRepository reports)
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", "2"), new Claim(ClaimTypes.Role, "2")], "test")) };
        return new(Mock.Of<IHttpContextAccessor>(row => row.HttpContext == context), Mock.Of<IMapper>(),
            new ConfigurationBuilder().Build(), access, reports, TimeProvider.System, PackageAccessFixture.UnrestrictedReports());
    }
}
