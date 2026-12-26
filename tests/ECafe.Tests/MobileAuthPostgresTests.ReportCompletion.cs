using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Repositories.Dashboard;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task ReportCompletionPgEarlierOrderReceiptAppearsInAccountSummaryAndCsv()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            var first = await setup.Orders.Include(order => order.OrderItems).SingleAsync();
            var line = Assert.Single(first.OrderItems);
            line.LineTotal = line.UnitPrice = line.UnitPriceSnapshot = 40;
            setup.Orders.Add(SettlementReportPgOrder(2201, 1, 60, true, 12));
            setup.Payments.Add(new Payment { RestaurantId = 1001, OrderId = first.Id, Amount = 40,
                PaymentMethodId = 4002, PaymentStatusId = 3002, CreatedByUserId = 1003,
                PaidAt = DateTime.UtcNow, ProviderName = "test-provider", ProviderRef = "first-order-only" });
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var repo = new DashboardRepository(db);
        var scope = new DashboardScope(1001, RoleCode.SuperAdmin, 1001, false);
        var period = SettlementReportPeriodPolicy.Resolve("today", null, null, "Asia/Baku", DateTimeOffset.UtcNow, 0);
        var request = new DashboardReportRequest { Kind = "account-sales", Period = "today", RestaurantId = 1001 };
        var summary = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.AccountSales, request, false, default);
        var row = Assert.Single(summary.Detail!.Rows);
        Assert.Equal(2m, row.Cells[4].Number);
        Assert.Equal(100m, row.Cells[6].Number);
        Assert.Equal("4002", row.Cells[10].Text);
        Assert.Equal("1003", row.Cells[11].Text);
        var export = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.AccountSales, request, true, default);
        var response = DashboardReportResponseMapper.Map(scope.Role, request, period, DateTime.UtcNow, DashboardReportKind.AccountSales, export, true);
        var csv = System.Text.Encoding.UTF8.GetString(DashboardReportCsvMapper.Map(response).Content);
        Assert.Contains("\"paymentMethodIds\",\"paymentRecorderIds\"", csv);
        Assert.Contains("\"4002\",\"1003\"", csv);
        Assert.Equal(100m, Assert.Single(export.OperationalMetrics!, metric => metric.Key == "salesAmount").Value);
    }

    [StockPostgresFact]
    public async Task ReportCompletionPgAccountProductAndWaiterUseDistinctAccountsAndHistoricalCost()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            var line = await setup.OrderItems.SingleAsync();
            line.LineTotal = line.UnitPrice = line.UnitPriceSnapshot = 100;
            line.IngredientCostSnapshot = 60;
            line.ConsumedQuantitySnapshot = 1;
            setup.Orders.Add(SettlementReportPgOrder(2001, 2, 10, true, 8));
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var repository = new DashboardRepository(db);
        var scope = new DashboardScope(1001, RoleCode.SuperAdmin, 1001, false);
        var period = SettlementReportPeriodPolicy.Resolve("year", null, null, "Asia/Baku", DateTimeOffset.UtcNow, 0);
        var request = new DashboardReportRequest { RestaurantId = 1001, Period = "year", DayStartHour = 0 };
        var account = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.AccountSales, request, false, default);
        Assert.Equal(1, account.Totals.RowCount);
        Assert.Equal(120m, Assert.Single(account.OperationalMetrics!, row => row.Key == "salesAmount").Value);
        Assert.Equal(52m, Assert.Single(account.OperationalMetrics!, row => row.Key == "grossProfit").Value);
        Assert.Equal(12, account.Months!.Count);
        var waiter = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.WaiterSales, request, false, default);
        var cells = Assert.Single(waiter.Detail!.Rows).Cells;
        Assert.Equal(1, cells[4].Number);
        Assert.Equal(2, cells[5].Number);
        Assert.Equal(120, cells[7].Number);
        Assert.Null(cells[8].Number);
        var product = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.ProductProfit, request, false, default);
        Assert.Equal(1, product.Totals.RowCount);
        Assert.Equal(68m, Assert.Single(product.OperationalMetrics!, row => row.Key == "ingredientCost").Value);
        request.OrderId = 2001;
        var detail = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default);
        Assert.Equal(20m, Assert.Single(detail.OperationalMetrics!, row => row.Key == "salesAmount").Value);
        request.OrderId = 999999;
        Assert.Empty((await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default)).Detail!.Rows);
        request.OrderId = null;
        request.TableSessionId = 999999;
        Assert.Empty((await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.AccountSales, request, false, default)).Detail!.Rows);
        request.TableSessionId = null;
        var changed = await db.OrderItems.SingleAsync(row => row.OrderId == 2001);
        changed.IngredientCostSnapshot = null;
        await db.SaveChangesAsync();
        var incomplete = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.ProductProfit, request, false, default);
        Assert.DoesNotContain(incomplete.OperationalMetrics!, row => row.Key == "grossProfit");
        Assert.Null(Assert.Single(incomplete.Detail!.Rows).Cells[8].Number);
        Assert.Empty((await repository.GetFinanceReportAsync(scope with { RestaurantId = 9999 }, period,
            DashboardReportKind.AccountSales, request, false, default)).Detail!.Rows);
    }

    [StockPostgresFact]
    public async Task ReportCompletionPgSettingPersistsAndStaleConcurrentContextIsRejected()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var first = fixture.Context();
        var actor = await first.Users.SingleAsync(row => row.Id == 1001);
        actor.RoleId = (int)RoleCode.SuperAdmin;
        await first.SaveChangesAsync();
        await using var stale = fixture.Context();
        var current = await first.Restaurants.SingleAsync(row => row.Id == 1001);
        var old = await stale.Restaurants.SingleAsync(row => row.Id == 1001);
        Assert.Equal(0, current.ReportDayStartHour);
        ReportDaySettingPolicy.Apply(current, 4, 1);
        await first.SaveChangesAsync();
        ReportDaySettingPolicy.Apply(old, 5, 1);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
        await using var reload = fixture.Context();
        var saved = await reload.Restaurants.SingleAsync(row => row.Id == 1001);
        Assert.Equal(4, saved.ReportDayStartHour);
        Assert.Equal(2, saved.ReportDayVersion);
        var access = await new DashboardRepository(reload).ResolveAccessAsync(new(1001, RoleCode.SuperAdmin, 1001, false), default);
        Assert.Equal(4, access!.ReportDayStartHour);
        Assert.Equal(2, Assert.Single(access.Restaurants, row => row.Id == 1001).ReportDayVersion);
        Assert.False(reload.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task ReportCompletionPgActualMigrationDefaultsPreservesDataAndGuardsRollback()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var db = fixture.Context();
        var name = await db.Restaurants.Where(row => row.Id == 1001).Select(row => row.Name).SingleAsync();
        var migrations = db.Database.GetMigrations().ToArray();
        var current = migrations.Single(row => row.EndsWith("_AddRestaurantReportDay", StringComparison.Ordinal));
        var previous = migrations[Array.IndexOf(migrations, current) - 1];
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
                "ProductVersion" character varying(32) NOT NULL)
            """);
        var migrator = db.GetService<IMigrator>();
        await db.Database.ExecuteSqlRawAsync(migrator.GenerateScript(current, previous, MigrationsSqlGenerationOptions.NoTransactions));
        await db.Database.ExecuteSqlRawAsync(migrator.GenerateScript(previous, current, MigrationsSqlGenerationOptions.NoTransactions));
        var restaurant = await db.Restaurants.SingleAsync(row => row.Id == 1001);
        Assert.Equal(name, restaurant.Name);
        Assert.Equal(0, restaurant.ReportDayStartHour);
        Assert.Equal(1, restaurant.ReportDayVersion);
        ReportDaySettingPolicy.Apply(restaurant, 4, 1);
        await db.SaveChangesAsync();
        var down = new ECafe.Infrastructure.Migrations.AddRestaurantReportDay();
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(down.DownOperations.First());
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(guard.Sql));
        Assert.Equal("P0001", error.SqlState);
        Assert.Equal(4, await db.Restaurants.Where(row => row.Id == 1001).Select(row => row.ReportDayStartHour).SingleAsync());
    }

    [StockPostgresFact]
    public async Task ReportCompletionPgGlobalCountsPaginationDataFilterAndPaymentLabelsStayCanonical()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            var service = ManualSettlementPgScope(setup, 1003);
            var context = await service.ContextAsync(1001, default);
            await service.RecordAsync(1001, new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount,
                "3", "0", "10", true, false), default);
            for (var index = 0; index < 25; index++)
            {
                var order = SettlementReportPgOrder(2100 + index, 1, 1, true, .5m);
                order.TableSessionId = null;
                setup.Orders.Add(order);
            }
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var repository = new DashboardRepository(db);
        var scope = new DashboardScope(1001, RoleCode.SuperAdmin, null, false);
        var period = SettlementReportPeriodPolicy.Resolve("today", null, null, "Asia/Baku", DateTimeOffset.UtcNow, 0);
        var request = new DashboardReportRequest { DataRestaurantId = 1001, PageIndex = 2 };
        var accounts = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.AccountSales, request, false, default);
        Assert.Equal(26, accounts.Totals.RowCount);
        Assert.Equal(6, accounts.Detail!.Rows.Count);
        request.PageIndex = 1;
        request.TableSessionId = 1001;
        var sales = await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default);
        var row = Assert.Single(sales.Detail!.Rows);
        Assert.Equal("4001", row.Cells[12].Text);
        Assert.Equal("1003", row.Cells[13].Text);
        Assert.Equal(1004, row.Cells[3].Number);
        request.DataRestaurantId = 9999;
        Assert.Empty((await repository.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default)).Detail!.Rows);
    }
}
