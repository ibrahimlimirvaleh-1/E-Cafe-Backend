using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Repositories.Dashboard;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task SettlementReportPgSalesAndRecorderAreDifferentAndFiltersApplyGlobally()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            var line = await setup.OrderItems.SingleAsync();
            line.UnitPrice = line.UnitPriceSnapshot = line.LineTotal = 100;
            line.IngredientCostSnapshot = 60;
            line.ConsumedQuantitySnapshot = 1;
            await setup.SaveChangesAsync();
            var service = ManualSettlementPgScope(setup, 1003);
            var context = await service.ContextAsync(1001, default);
            await service.RecordAsync(1001, new(Guid.NewGuid(), context.BillFingerprint, "100.00", "30", "0", "50", true, false), default);
        }
        await using var db = fixture.Context();
        var repo = new DashboardRepository(db);
        var request = new DashboardReportRequest { Kind = "sales", PaymentMethodId = 4001, SalesWaiterId = 1004, PaymentRecorderId = 1003 };
        var period = DashboardPeriodPolicy.Resolve("today", null, null, "Asia/Baku", DateTimeOffset.UtcNow);
        var scope = new DashboardScope(1001, RoleCode.SuperAdmin, 1001, false);
        var sales = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default);
        Assert.Equal(100m, Assert.Single(sales.OperationalMetrics!, row => row.Key == "salesAmount").Value);
        Assert.Equal(40m, Assert.Single(sales.OperationalMetrics!, row => row.Key == "grossProfit").Value);
        Assert.Equal(40m, Assert.Single(sales.OperationalMetrics!, row => row.Key == "grossMargin").Value);
        Assert.Single(sales.Detail!.Rows);
        request.Kind = "payments";
        var paid = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Payments, request, false, default);
        Assert.Equal(30m, paid.Totals.CollectedAmount);
        Assert.Equal(1003, Assert.Single(paid.Payments).RecordedByUserId);
        Assert.Equal(new[] { 1004 }, Assert.Single(paid.Payments).SalesWaiterUserIds);
        var options = await repo.GetFinanceFilterOptionsAsync(scope, default);
        Assert.Contains(options.SalesWaiters, row => row.Id == 1004 && row.Name == "Payment");
        Assert.Contains(options.PaymentRecorders, row => row.Id == 1003 && row.Name == "Payment");
        Assert.DoesNotContain(options.PaymentRecorders, row => row.Id == 1004);
        var foreign = await repo.GetFinanceFilterOptionsAsync(scope with { RestaurantId = 1002 }, default);
        Assert.Empty(foreign.PaymentRecorders);
        Assert.Empty(foreign.SalesWaiters);
        Assert.Equal("70.00", (await ManualSettlementPgScope(db).ContextAsync(1001, default)).RemainingAmount);
        request.PaymentRecorderId = 1004;
        Assert.Empty((await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default)).Detail!.Rows);
        request.PaymentRecorderId = 1003;
        request.PaymentMethodId = 4002;
        Assert.Empty((await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Sales, request, false, default)).Detail!.Rows);
    }

    [StockPostgresFact]
    public async Task SettlementReportPgSalesPageTwoAndTwelveMonthsUseFullFilteredSetAndUnknownCost()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            for (var id = 2001; id <= 2021; id++)
                setup.Orders.Add(SettlementReportPgOrder(id, 1, 10, true, null));
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var request = new DashboardReportRequest { Kind = "sales", Period = "year", PageIndex = 2 };
        var period = SettlementReportPeriodPolicy.Resolve("year", null, null, "Asia/Baku", DateTimeOffset.UtcNow, 0);
        var report = await new DashboardRepository(db).GetFinanceReportAsync(new(1001, RoleCode.SuperAdmin, 1001, false),
            period, DashboardReportKind.Sales, request, false, default);
        Assert.Equal(22, report.Totals.RowCount);
        Assert.Equal(2, report.Detail!.Rows.Count);
        Assert.Equal(217m, Assert.Single(report.OperationalMetrics!, row => row.Key == "salesAmount").Value);
        Assert.DoesNotContain(report.OperationalMetrics!, row => row.Key is "grossProfit" or "grossMargin");
        Assert.Equal(12, report.Months!.Count);
        Assert.Equal(217m, report.Months.Sum(row => row.Amount));
        Assert.Equal(22, report.Months.Sum(row => row.Quantity));
    }

    [StockPostgresFact]
    public async Task SettlementReportPgPurchasesExcludeOpeningReturnsAndCorrectionsAndKeepUnknownCost()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            setup.InventoryItems.Add(new InventoryItem { Id = 1001, RestaurantId = 1001, Name = "Ingredient", UnitId = 1, IsActive = true });
            setup.InventoryMovements.AddRange(
                new InventoryMovement { InventoryItemId = 1001, RestaurantId = 1001, UnitId = 1, QuantityChange = 10, CostAmount = 20, MovementTypeId = 1 },
                new InventoryMovement { InventoryItemId = 1001, RestaurantId = 1001, UnitId = 1, QuantityChange = 2, CostAmount = null, MovementTypeId = 1 },
                new InventoryMovement { InventoryItemId = 1001, RestaurantId = 1001, UnitId = 1, QuantityChange = 50, CostAmount = 500, MovementTypeId = 2 },
                new InventoryMovement { InventoryItemId = 1001, RestaurantId = 1001, UnitId = 1, QuantityChange = 4, CostAmount = 400, MovementTypeId = 6 },
                new InventoryMovement { InventoryItemId = 1001, RestaurantId = 1001, UnitId = 1, QuantityChange = 5, CostAmount = 500, MovementTypeId = 7 });
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var request = new DashboardReportRequest { Kind = "purchases", Period = "year" };
        var period = SettlementReportPeriodPolicy.Resolve("year", null, null, "Asia/Baku", DateTimeOffset.UtcNow, 0);
        var report = await new DashboardRepository(db).GetFinanceReportAsync(new(1001, RoleCode.SuperAdmin, 1001, false),
            period, DashboardReportKind.Purchases, request, false, default);
        Assert.Equal(2, report.Totals.RowCount);
        Assert.DoesNotContain(report.OperationalMetrics!, row => row.Key == "purchaseAmount");
        Assert.Contains(report.Detail!.Rows, row => row.Cells.Last().Number == 20);
        Assert.Contains(report.Detail.Rows, row => row.Cells.Last().Number == null);
        Assert.Equal(12, report.Months!.Count);
        Assert.Single(report.Months, row => row.Incomplete && row.Amount == null);
    }

    [StockPostgresFact]
    public async Task SettlementReportPgReadyIsProductionAndPreparingIsNotAndPartialHistoryStaysUnknown()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            var order = await setup.Orders.SingleAsync();
            order.ReadyAt = DateTime.UtcNow.AddMinutes(-1);
            var line = await setup.OrderItems.SingleAsync();
            line.IngredientCostSnapshot = 0.8m;
            line.ConsumedQuantitySnapshot = 1;
            setup.Orders.Add(SettlementReportPgOrder(2001, 4, 10, false, 3.2m));
            var preparing = SettlementReportPgOrder(2002, 9, 10, false, 7.2m);
            preparing.ReadyAt = null;
            preparing.StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Preparing);
            preparing.PreparingAt = DateTime.UtcNow.AddMinutes(-2);
            setup.Orders.Add(preparing);
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var request = new DashboardReportRequest { Kind = "production", Period = "year" };
        var period = SettlementReportPeriodPolicy.Resolve("year", null, null, "Asia/Baku", DateTimeOffset.UtcNow, 0);
        var repo = new DashboardRepository(db);
        var scope = new DashboardScope(1001, RoleCode.SuperAdmin, 1001, false);
        var report = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Production, request, false, default);
        Assert.Equal(5m, Assert.Single(report.OperationalMetrics!, row => row.Key == "producedUnits").Value);
        Assert.Equal(4m, Assert.Single(report.OperationalMetrics!, row => row.Key == "productionCost").Value);
        Assert.Equal(1m, Assert.Single(report.OperationalMetrics!, row => row.Key == "preparingOrders").Value);
        Assert.Equal(2, report.Totals.RowCount);
        (await db.OrderItems.SingleAsync(row => row.Id == 2001)).CancelledQuantity = 1;
        await db.SaveChangesAsync();
        var incomplete = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.Production, request, false, default);
        Assert.DoesNotContain(incomplete.OperationalMetrics!, row => row.Key is "producedUnits" or "productionCost");
        Assert.Single(incomplete.Months!, row => row.Incomplete && row.Quantity == null && row.Amount == null);
    }

    [StockPostgresFact]
    public async Task SettlementReportPgTopLeastRankByQuantityAndNeverSoldIsSeparateAcrossHistory()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var setup = fixture.Context())
        {
            setup.Items.AddRange(new Item { Id = 2001, RestaurantId = 1001, CategoryId = 1001, Name = "High price", BasePrice = 50,
                    StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.ItemStatus, (int)ItemStatus.Available), IsActive = true, IsAvailable = true },
                new Item { Id = 2002, RestaurantId = 1001, CategoryId = 1001, Name = "Never sold", BasePrice = 5,
                    StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.ItemStatus, (int)ItemStatus.Available), IsActive = true, IsAvailable = true });
            setup.Orders.Add(SettlementReportPgOrder(2001, 4, 1, true, 1));
            var expensive = SettlementReportPgOrder(2002, 2, 50, true, 10);
            expensive.OrderItems.Single().ItemId = 2001;
            setup.Orders.Add(expensive);
            await setup.SaveChangesAsync();
        }
        await using var db = fixture.Context();
        var repo = new DashboardRepository(db);
        var scope = new DashboardScope(1001, RoleCode.SuperAdmin, 1001, false);
        var request = new DashboardReportRequest { Kind = "product-sales" };
        var period = DashboardPeriodPolicy.Resolve("today", null, null, "Asia/Baku", DateTimeOffset.UtcNow);
        var report = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.ProductSales, request, false, default);
        Assert.Equal(1001, report.ProductRanks!.Top.First().ItemId);
        Assert.Equal(5, report.ProductRanks.Top.First().Quantity);
        Assert.Equal(2001, report.ProductRanks.Least.First().ItemId);
        Assert.Equal(100m, report.ProductRanks.Least.First().Amount);
        Assert.DoesNotContain(report.ProductRanks.Least, row => row.Quantity == 0);
        Assert.Equal(1, report.ProductRanks.NeverSoldTotal);
        request.ProductView = "never-sold";
        var unsold = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.ProductSales, request, false, default);
        Assert.Equal(2002m, Assert.Single(unsold.Detail!.Rows).Cells[0].Number);
        var historical = SettlementReportPgOrder(2003, 1, 5, true, 1);
        historical.OrderItems.Single().ItemId = 2002;
        historical.ServedAt = DateTime.UtcNow.AddYears(-1);
        db.Orders.Add(historical);
        await db.SaveChangesAsync();
        var after = await repo.GetFinanceReportAsync(scope, period, DashboardReportKind.ProductSales, request, false, default);
        Assert.Equal(0, after.ProductRanks!.NeverSoldTotal);
        Assert.Empty(after.Detail!.Rows);
    }

    /// <summary>Real server hesabatına təqdim/Ready və tarixi maya fərqini sınaqdan keçirmək üçün sintetik sətir yaradır.</summary>
    private static Order SettlementReportPgOrder(int id, int quantity, decimal price, bool served, decimal? cost)
        => new() { Id = id, RestaurantId = 1001, TableId = 1001, TableSessionId = 1001, ReservationId = 1001,
            CustomerUserId = 1001, WaiterUserId = 1004, SourceId = (int)OrderSource.Waiter, OpenedAt = DateTime.UtcNow,
            StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)(served ? OrderStatus.Served : OrderStatus.Ready)),
            ReadyAt = DateTime.UtcNow.AddMinutes(-1), ServedAt = served ? DateTime.UtcNow : null,
            OrderItems = [new OrderItem { Id = id, ItemId = 1001, NameSnapshot = "Test", Quantity = quantity, UnitPrice = price,
                UnitPriceSnapshot = price, LineTotal = quantity * price, IngredientCostSnapshot = cost, ConsumedQuantitySnapshot = quantity }] };
}
