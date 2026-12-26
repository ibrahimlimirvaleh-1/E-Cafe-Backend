using System.Security.Claims;
using System.Text;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.AuditLog.Concrete;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Dashboard;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Npgsql;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    private static readonly DateTime OriginalSaleTime = new(2026, 12, 29, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime CorrectionTime = new(2027, 1, 1, 1, 0, 0, DateTimeKind.Utc);

    [StockPostgresFact]
    public async Task ClosedSaleCorrectionPostgresRecordsOnceInItsOwnBusinessMonthAndKeepsOriginal()
    {
        await using var fixture = await ClosedSaleDatabaseAsync();
        var request = new ClosedSaleCorrectionRequest(Guid.NewGuid(), 1001, 1, 6, "duplicate-sale", "Duplicate entry");
        await using (var read = fixture.Context())
        {
            var lines = await ClosedSales(read).GetContextAsync(1001, 1001, default);
            Assert.Equal(6, Assert.Single(lines.Lines).RemainingQuantity);
            var reports = new DashboardRepository(read);
            var correctionOnly = new DashboardReportRequest { Kind = "sales-corrections", Period = "month", DayStartHour = 4 };
            var jan = SettlementReportPeriodPolicy.Resolve("month", null, null, "Asia/Baku", CorrectionTime, 4);
            Assert.Empty((await reports.GetFinanceReportAsync(new(1, RoleCode.SuperAdmin, 1001, false), jan,
                DashboardReportKind.SalesCorrections, correctionOnly, false, default)).Detail!.Rows);
        }
        var receipts = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var db = fixture.Context();
            return await ClosedSales(db).RecordAsync(1001, 1001, request, default);
        })).WaitAsync(TimeSpan.FromSeconds(30));
        var saved = Assert.Single(receipts.Distinct());
        Assert.Equal(-20m, saved.SalesAdjustment);
        Assert.Equal(-1m, saved.CommissionAdjustment);
        Assert.Equal(1004, saved.SalesWaiterId);
        Assert.Equal(5, saved.RemainingQuantity);
        Assert.Equal(CorrectionTime, saved.RecordedAtUtc);

        await using var db = fixture.Context();
        var service = ClosedSales(db);
        Assert.Equal(saved, await service.GetByRequestAsync(1001, 1001, request.RequestId, default));
        Assert.Equal(ErrorCode.ClosedSaleCorrectionRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.RecordAsync(1001, 1001, request with { Reason = "Different event" }, default))).Code);
        Assert.Equal(ErrorCode.ClosedSaleCorrectionChanged, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.RecordAsync(1001, 1001, request with { RequestId = Guid.NewGuid() }, default))).Code);
        Assert.Single(await db.Set<ClosedSaleCorrection>().ToListAsync());
        Assert.Equal(1, await PaymentPgAuditCountAsync(db, AuditActions.ClosedSaleCorrected));
        Assert.Equal(120m, (await db.OrderItems.SingleAsync()).LineTotal);
        Assert.Equal(120m, (await db.Payments.SingleAsync()).Amount);
        Assert.Empty(await db.OrderRefunds.ToListAsync());

        var repo = new DashboardRepository(db);
        var scope = new DashboardScope(1, RoleCode.SuperAdmin, 1001, false);
        var hour = (await db.Restaurants.SingleAsync(row => row.Id == 1001)).ReportDayStartHour;
        var december = SettlementReportPeriodPolicy.Resolve("custom", new(2026, 12, 1), new(2026, 12, 31), "Asia/Baku", OriginalSaleTime, hour);
        var january = SettlementReportPeriodPolicy.Resolve("custom", new(2027, 1, 1), new(2027, 1, 31), "Asia/Baku", CorrectionTime, hour);
        Assert.Equal(12, december.From.Month);
        Assert.Equal(1, january.From.Month);
        var report = new DashboardReportRequest { Kind = "sales", Period = "custom", DayStartHour = hour };
        var sold = await repo.GetFinanceReportAsync(scope, december, DashboardReportKind.Sales, report, false, default);
        Assert.Equal(120m, CorrectionMetric(sold, "salesAmount"));
        Assert.Null(CorrectionMetric(sold, "salesAdjustment"));
        var current = await repo.GetFinanceReportAsync(scope, january, DashboardReportKind.Sales, report, false, default);
        Assert.Equal(-20m, CorrectionMetric(current, "salesAdjustment"));
        Assert.Equal(-20m, CorrectionMetric(current, "netSalesAmount"));
        report.Kind = "waiter-commission";
        var oldFee = await repo.GetFinanceReportAsync(scope, december, DashboardReportKind.WaiterCommission, report, false, default);
        Assert.Equal(6m, CorrectionMetric(oldFee, "knownCommissionAmount"));
        Assert.Null(CorrectionMetric(oldFee, "commissionAdjustment"));
        var newFee = await repo.GetFinanceReportAsync(scope, january, DashboardReportKind.WaiterCommission, report, false, default);
        Assert.Equal(-1m, CorrectionMetric(newFee, "netCommissionAmount"));
        report.Kind = "sales-corrections";
        report.TableSessionId = 1001;
        var detail = await repo.GetFinanceReportAsync(scope, january, DashboardReportKind.SalesCorrections, report, true, default);
        Assert.Equal(100m, CorrectionMetric(detail, "accountNetSales"));
        Assert.Equal(5m, CorrectionMetric(detail, "accountNetCommission"));
        Assert.Equal(-20m, CorrectionMetric(detail, "salesAdjustment"));
        Assert.Equal(-1m, CorrectionMetric(detail, "commissionAdjustment"));
        var mapped = DashboardReportResponseMapper.Map(scope.Role, report, january, CorrectionTime, DashboardReportKind.SalesCorrections, detail, true);
        var csv = Encoding.UTF8.GetString(DashboardReportCsvMapper.Map(mapped).Content);
        Assert.Contains("salesAdjustment", csv);
        Assert.Contains("\"-1.00\"", csv);
        var foreign = await repo.GetFinanceReportAsync(scope with { RestaurantId = 1002 }, january, DashboardReportKind.SalesCorrections, report, false, default);
        Assert.Empty(foreign.Detail!.Rows);
        Assert.Null(CorrectionMetric(foreign, "accountNetSales"));
        var boundary = SettlementReportPeriodPolicy.Resolve("custom", new(2026, 12, 1), new(2026, 12, 31), "Asia/Baku", CorrectionTime, 6);
        Assert.Equal(12, boundary.From.Month);
        Assert.Single((await repo.GetFinanceReportAsync(scope, boundary, DashboardReportKind.SalesCorrections, report, false, default)).Detail!.Rows);
        var entry = await db.Set<ClosedSaleCorrection>().SingleAsync();
        entry.Reason = "Changed history";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(false));
        db.ChangeTracker.Clear();
        var assembly = db.GetService<IMigrationsAssembly>();
        var latest = assembly.Migrations.Single(row => row.Key.EndsWith("_AddClosedSaleCorrections", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(latest.Value, db.Database.ProviderName!);
        var down = db.GetService<IMigrationsSqlGenerator>().Generate(migration.DownOperations);
        var blocked = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(down[0].CommandText));
        Assert.Equal("P0001", blocked.SqlState);
    }

    [StockPostgresFact]
    public async Task ClosedSaleCorrectionPostgresProtectsTenantAndLegacyAndGuardsMigration()
    {
        await using var fixture = await ClosedSaleDatabaseAsync(capture: false);
        await using var db = fixture.Context();
        var request = new ClosedSaleCorrectionRequest(Guid.NewGuid(), 1001, 1, 6, "wrong-sale", "Original line unavailable");
        var scope = ClosedSales(db);
        Assert.False((await scope.GetContextAsync(1001, 1001, default)).CanRecord);
        Assert.Equal(ErrorCode.ClosedSaleCorrectionChanged, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            scope.RecordAsync(1001, 1001, request, default))).Code);
        await Assert.ThrowsAsync<ForbiddenException>(() => ClosedSales(db, 1005, 1002).RecordAsync(1001, 1001, request, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => ClosedSales(db, 1004).GetContextAsync(1001, 1001, default));
        await Assert.ThrowsAsync<BadRequestException>(() => scope.RecordAsync(1001, 1001, request with { Kind = "refund" }, default));
        Assert.Empty(await db.Set<ClosedSaleCorrection>().ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        var assembly = db.GetService<IMigrationsAssembly>();
        var entry = assembly.Migrations.Single(pair => pair.Key.EndsWith("_AddClosedSaleCorrections", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(entry.Value, db.Database.ProviderName!);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Null((await db.Orders.SingleAsync()).CommissionRatePercent);
        Assert.Empty(await db.Set<ClosedSaleCorrection>().ToListAsync());
    }

    [StockPostgresFact]
    public async Task ClosedSaleCorrectionPostgresSharesReceiptFiltersAcrossTotalsDetailAndCsv()
    {
        await using var fixture = await ClosedSaleDatabaseAsync();
        await using var db = fixture.Context();
        var online = await db.Payments.SingleAsync();
        online.CreatedByUserId = 1003;
        db.Payments.Add(new()
        {
            RestaurantId = 1001, OrderId = 1001, Amount = 10, PaymentMethodId = 4002, PaymentStatusId = 3002,
            CreatedByUserId = 1004, PaidAt = online.PaidAt, ProviderName = "fixture", ProviderRef = Guid.NewGuid().ToString()
        });
        await db.SaveChangesAsync();
        await ClosedSales(db).RecordAsync(1001, 1001,
            new(Guid.NewGuid(), 1001, 1, 6, "duplicate-sale", "Receipt filter match"), default);

        var repo = new DashboardRepository(db);
        var scope = new DashboardScope(1, RoleCode.SuperAdmin, 1001, false);
        var period = SettlementReportPeriodPolicy.Resolve("custom", new(2026, 12, 1), new(2027, 1, 31), "Asia/Baku", CorrectionTime, 4);
        var january = SettlementReportPeriodPolicy.Resolve("custom", new(2027, 1, 1), new(2027, 1, 31), "Asia/Baku", CorrectionTime, 4);
        var request = new DashboardReportRequest { Kind = "sales", Period = "custom", DayStartHour = 4, SalesWaiterId = 1004 };

        foreach (var (method, recorder, matches) in new (int?, int?, bool)[]
        {
            (null, null, true), (4003, null, true), (null, 1003, true), (4003, 1003, true), (4002, 1004, true),
            (4001, null, false), (4003, 1004, false)
        })
        {
            request.PaymentMethodId = method;
            request.PaymentRecorderId = recorder;
            var sales = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default);
            Assert.Equal(matches ? 120m : 0m, CorrectionMetric(sales, "salesAmount"));
            Assert.Equal(matches ? -20m : null, CorrectionMetric(sales, "salesAdjustment"));
            Assert.Equal(matches ? 100m : null, CorrectionMetric(sales, "netSalesAmount"));
        }

        request.PaymentMethodId = 4003;
        request.PaymentRecorderId = 1003;
        request.TableSessionId = 1001;
        var januarySales = await repo.GetFinanceReportAsync(scope, january, DashboardReportKind.AccountSales, request, false, default);
        Assert.Empty(januarySales.Detail!.Rows);
        Assert.Equal(-20m, CorrectionMetric(januarySales, "netSalesAmount"));
        var account = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.AccountSales, request, false, default);
        Assert.Equal(100m, CorrectionMetric(account, "netSalesAmount"));

        request.Kind = "sales-corrections";
        request.SalesWaiterId = null;
        var corrections = await repo.GetFinanceReportAsync(scope, january, DashboardReportKind.SalesCorrections, request, true, default);
        Assert.Single(corrections.Detail!.Rows);
        Assert.Null(CorrectionMetric(corrections, "accountNetSales"));
        var response = DashboardReportResponseMapper.Map(scope.Role, request, january, CorrectionTime,
            DashboardReportKind.SalesCorrections, corrections, true);
        var csv = Encoding.UTF8.GetString(DashboardReportCsvMapper.Map(response).Content);
        Assert.Contains("\"-20.00\"", csv);
        Assert.Contains("\"-1.00\"", csv);
        request.PaymentRecorderId = 1004;
        var mismatched = await repo.GetFinanceReportAsync(scope, january, DashboardReportKind.SalesCorrections, request, true, default);
        Assert.Empty(mismatched.Detail!.Rows);
        Assert.Equal(0m, CorrectionMetric(mismatched, "salesAdjustment"));
    }

    /// <summary>GUID-li test bazasında məbləği 120 olan ilkin satışı və həqiqi bağlanış nüsxəsini qurur, heç bir provayderə müraciət etmir.</summary>
    private static async Task<Database> ClosedSaleDatabaseAsync(bool capture = true)
    {
        var fixture = await ManualSettlementPgDatabaseAsync();
        try
        {
            await using var db = fixture.Context();
            var restaurant = await db.Restaurants.SingleAsync(row => row.Id == 1001);
            restaurant.TimeZone = "Asia/Baku";
            restaurant.ReportDayStartHour = 4;
            var order = await db.Orders.Include(row => row.OrderItems).SingleAsync();
            order.ServedAt = OriginalSaleTime;
            var line = Assert.Single(order.OrderItems);
            line.Quantity = 6;
            line.UnitPrice = 20;
            line.UnitPriceSnapshot = 20;
            line.LineTotal = 120;
            if (capture) ServiceCommissionPolicy.CaptureServedSale(order, 5m);
            var session = await db.TableSessions.SingleAsync();
            session.OpenedAt = OriginalSaleTime.AddHours(-1);
            var payment = new Payment
            {
                RestaurantId = 1001, TableSessionId = session.Id, Amount = 120, PaymentMethodId = 4003, PaymentStatusId = 3002,
                PaidAt = OriginalSaleTime.AddMinutes(5), BillFingerprint = "fixture", ProviderName = "fixture", ProviderRef = Guid.NewGuid().ToString()
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            session = (await new TableSessionRepository(db).GetForBillingAsync(1001, true, default))!;
            var close = OriginalSaleTime.AddMinutes(10);
            ServiceCommissionPolicy.AccrueAtClose(session, close);
            session.StatusId = StatusIds.TableSession(TableSessionStatus.Closed);
            session.ClosedAt = close;
            var receipt = Assert.Single(session.Payments);
            receipt.RefundedAt = CorrectionTime.AddMinutes(-15);
            var farFuture = CorrectionTime.AddDays(1);
            foreach (var auth in await db.UserRefreshTokens.ToListAsync()) auth.ExpiresAt = farFuture;
            db.UserRefreshTokens.Add(new() { UserId = 1005, TokenHash = "foreign-correction", SessionId = "manual-device", ExpiresAt = farFuture });
            await db.SaveChangesAsync();
            return fixture;
        }
        catch { await fixture.DisposeAsync(); throw; }
    }

    /// <summary>Manager, ofisiant və yad restoran üçün real repository, PostgreSQL kilidi və transactional audit-i istifadə edir.</summary>
    private static ClosedSaleCorrectionManager ClosedSales(ECafeDbContext db, int actor = 1003, int restaurant = 1001)
    {
        var role = actor == 1004 ? RoleCode.Waiter : RoleCode.Manager;
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", actor.ToString()), new Claim(ClaimTypes.Role, ((int)role).ToString()),
            new Claim("restaurantId", restaurant.ToString()), new Claim("sessionId", "manual-device"),
            new Claim("sessionVersion", "0")], "test")) };
        context.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = restaurant.ToString();
        context.Request.Headers[RequestHeaderNames.ActiveRoleId] = ((int)role).ToString();
        var accessor = Mock.Of<IHttpContextAccessor>(value => value.HttpContext == context);
        var config = new ConfigurationBuilder().Build();
        var mapper = Mock.Of<IMapper>();
        var audit = new AuditLogManager(accessor, mapper, config, new BaseRepository<AuditLog>(db), new BaseRepository<OutboxEvent>(db));
        return new(accessor, mapper, config, new WorkspaceOrderRepository(db), new TableSessionRepository(db), new TableRepository(db),
            new UserRepository(db), new UserRefreshTokenRepository(db), new BaseRepository<RolePermission>(db), new BaseRepository<ClosedSaleCorrection>(db),
            new PaymentPgTransactions(db, Mock.Of<INotificationChangeDispatcher>()), new CorrectionClock(), audit);
    }

    /// <summary>Hesabatda olmayan metriyi sıfırla qarışdırmadan dəyəri oxuyur.</summary>
    private static decimal? CorrectionMetric(DashboardReportData data, string key)
        => data.OperationalMetrics?.SingleOrDefault(row => row.Key == key)?.Value;

    private sealed class CorrectionClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => CorrectionTime;
    }
}
