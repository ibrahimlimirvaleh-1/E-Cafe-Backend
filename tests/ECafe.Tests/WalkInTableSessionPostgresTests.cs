using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.DTOs.Order;
using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.Payments;
using ECafe.Application.Services.Payments.Concrete;
using ECafe.Application.Services.TableSessions.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Dashboard;
using ECafe.Infrastructure.Repositories.InventoryItem;
using ECafe.Infrastructure.Repositories.InventoryMovement;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Recipe;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Infrastructure.Services.Payments;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task WalkInOpenStoresServerOwnershipAndReplaysOneSessionWithoutInventingAReservation()
    {
        await using var f = await WalkInDatabaseAsync();
        var audit = new Mock<IAuditLogService>();
        var request = await WalkInRequestAsync(f);
        await using (var db = f.Context())
        {
            var service = WalkInService(db, audit: audit);
            var first = await service.OpenAsync(1001, request);
            var replay = await service.OpenAsync(1001, request);
            Assert.Equal(first.Id, replay.Id);
            Assert.Equal(2, first.PeopleCount);
            Assert.Equal(request.ExpectedMustVacateAt, first.MustVacateAt);
            Assert.Null(first.ReservationId);
            Assert.Null(first.CustomerName);
            Assert.Equal(7001, first.StatusId);
        }
        await using var read = f.Context();
        var session = await read.TableSessions.SingleAsync();
        Assert.Equal(1001, session.WaiterUserId);
        Assert.Equal(WalkInNow, session.OpenedAt);
        Assert.Equal(request.RequestId, session.OpeningRequestId);
        Assert.Empty(await read.Reservations.ToListAsync());
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Single(audit.Invocations, call => Equals(call.Arguments[1], AuditActions.WalkInTableOpened));
    }

    [StockPostgresFact]
    public async Task WalkInConcurrentDifferentKeysOrWaitersCannotOpenTheSameTableTwice()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TryWalkInOpenAsync(WalkInService(a), request),
            TryWalkInOpenAsync(WalkInService(b, actor: 1005), request with { RequestId = Guid.NewGuid() }))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, result => result.Error == null);
        Assert.Equal(ErrorCode.TableAlreadyReserved, Assert.Single(results, result => result.Error != null).Error!.Code);
        await using var read = f.Context();
        Assert.Single(await read.TableSessions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInConcurrentSameKeyReturnsOneSessionAndCannotMoveTheKeyToAnotherTable()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(WalkInService(a).OpenAsync(1001, request), WalkInService(b).OpenAsync(1001, request))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(results[0].Id, results[1].Id);
        await using var c = f.Context();
        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(c).OpenAsync(1001, request with { TableId = 1002 }));
        Assert.Equal(ErrorCode.WalkInRequestConflict, conflict.Code);
        Assert.Single(await c.TableSessions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInDifferentTablesCompetingForOneKeyReturnConflictRatherThanDuplicateOrServerError()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TryWalkInOpenAsync(WalkInService(a), request),
            TryWalkInOpenAsync(WalkInService(b), request with { TableId = 1002 })).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, result => result.Error == null);
        Assert.Equal(ErrorCode.WalkInRequestConflict, Assert.Single(results, result => result.Error != null).Error!.Code);
        await using var read = f.Context();
        Assert.Single(await read.TableSessions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInUsesGuestCapacityPagingOvernightHoursAndNotTheReservationArrivalCutoff()
    {
        await using var f = await WalkInDatabaseAsync();
        await using var db = f.Context();
        var service = WalkInService(db);
        var first = await service.GetTablesAsync(1001, 2, new() { PageNumber = 1, PageSize = 1 });
        var second = await service.GetTablesAsync(1001, 2, new() { PageNumber = 2, PageSize = 1 });
        Assert.Equal(2, first.TotalCount);
        Assert.NotEqual(Assert.Single(first.Items).TableId, Assert.Single(second.Items).TableId);
        Assert.Empty((await service.GetTablesAsync(1001, 3, new())).Items);
        var overnight = WalkInService(db, clock: new WalkInClock(WalkInNow.AddHours(14)));
        Assert.Equal(2, (await overnight.GetTablesAsync(1001, 2, new())).TotalCount);
        Assert.Equal(WalkInNow.AddHours(15), Assert.Single(first.Items).MustVacateAt.UtcDateTime);
        var closed = WalkInService(db, clock: new WalkInClock(WalkInNow.AddHours(15).AddMinutes(1)));
        Assert.Empty((await closed.GetTablesAsync(1001, 2, new())).Items);
    }

    [StockPostgresFact]
    public async Task WalkInHoldsNextBookingBufferAndRejectsChangedOrNearReservationTerms()
    {
        await using var f = await WalkInDatabaseAsync();
        var old = await WalkInRequestAsync(f);
        await using (var db = f.Context())
        {
            db.Reservations.Add(WalkInReservation(2001, WalkInNow.AddHours(2)));
            await db.SaveChangesAsync();
        }
        var current = await WalkInRequestAsync(f);
        Assert.Equal(WalkInNow.AddMinutes(105), current.ExpectedMustVacateAt.UtcDateTime);
        await using (var db = f.Context())
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(db).OpenAsync(1001, old));
            Assert.Equal(ErrorCode.WalkInTermsChanged, error.Code);
        }
        await using (var db = f.Context())
        {
            (await db.Reservations.SingleAsync()).ReservedAt = WalkInNow.AddMinutes(10);
            await db.SaveChangesAsync();
            Assert.DoesNotContain((await WalkInService(db).GetTablesAsync(1001, 2, new())).Items, row => row.TableId == 1001);
            Assert.Equal(ErrorCode.TableAlreadyReserved, (await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(db).OpenAsync(1001, current))).Code);
        }
        await using var read = f.Context();
        Assert.Empty(await read.TableSessions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInOpenFailsForForgedRolesOtherRestaurantsInactiveAssignmentsAndNoContract()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        foreach (var actor in new[] { 1002, 1003, 1004, 1006 })
        {
            await using var db = f.Context();
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => WalkInService(db, actor: actor).OpenAsync(1001, request));
        }
        await using (var db = f.Context())
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => WalkInService(db).OpenAsync(1002, request));
        await using (var db = f.Context())
        {
            (await db.RestaurantContracts.SingleAsync()).StatusId = StatusIds.Contract(ContractStatus.Terminated);
            await db.SaveChangesAsync();
            Assert.Equal(ErrorCode.RestaurantActiveContractRequired,
                (await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(db).OpenAsync(1001, request))).Code);
            (await db.UserRestaurants.SingleAsync(row => row.UserId == 1001)).IsActive = false;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => WalkInService(db).OpenAsync(1001, request));
        }
        await using var read = f.Context();
        Assert.Empty(await read.TableSessions.ToListAsync());
    }

    [StockPostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WalkInFailedAuditLeavesNoSessionOrMoneyChangesWithEitherConsentValue(bool consent)
    {
        await using var f = await WalkInDatabaseAsync();
        var request = (await WalkInRequestAsync(f)) with { CustomerConsent = consent };
        await using (var db = f.Context())
            await Assert.ThrowsAsync<InvalidOperationException>(() => WalkInService(db, audit: FailingAudit()).OpenAsync(1001, request));
        await using var read = f.Context();
        Assert.Empty(await read.TableSessions.ToListAsync());
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInOrderKeepsRealStockConsumptionAndSimulationPaymentBeforeClosing()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        int sessionId;
        await using (var db = f.Context()) sessionId = (await WalkInService(db).OpenAsync(1001, request)).Id;
        int orderId;
        await using (var db = f.Context())
        {
            orderId = (await WalkInOrderService(db).CreateForWaiterAsync(1001, sessionId, Guid.NewGuid(),
                new() { Items = [new() { ItemId = 1001, Quantity = 1 }] })).Order.Id;
            await WalkInKitchenDispatch(db).SendAsync(1001, sessionId, orderId);
        }
        await using (var db = f.Context())
        {
            Assert.Equal(1m, (await db.InventoryItems.SingleAsync()).QuantityOnHand);
            Assert.Equal(0.25m, (await db.InventoryItems.SingleAsync()).QuantityReserved);
            await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(db).CompleteAsync(1001, sessionId));
        }
        await using (var db = f.Context())
        {
            await Service(db).AcceptAsync(1001, orderId);
            await Service(db).StartPreparingAsync(1001, orderId);
            await Service(db).MarkReadyAsync(1001, orderId);
            await WalkInOrderService(db).MarkServedAsync(1001, sessionId, orderId);
        }
        await using (var db = f.Context())
            Assert.Equal(ErrorCode.SessionBillUnpaid, (await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(db).CompleteAsync(1001, sessionId))).Code);
        await using (var db = f.Context())
        {
            var billing = WalkInBilling(db);
            var payment = await billing.CheckoutAsync(sessionId, Guid.NewGuid().ToString("D"), default);
            await billing.SimulateAsync(sessionId, payment.Id, ProviderOperationStatus.Succeeded, default);
        }
        await using (var db = f.Context())
        {
            var first = await WalkInService(db).CompleteAsync(1001, sessionId);
            var again = await WalkInService(db).CompleteAsync(1001, sessionId);
            Assert.Equal(7002, first.StatusId);
            Assert.Equal(first.StatusId, again.StatusId);
            var replay = await WalkInService(db).OpenAsync(1001, request);
            Assert.Equal(sessionId, replay.Id);
            Assert.Equal(7002, replay.StatusId);
        }
        await using var read = f.Context();
        Assert.Equal(0.75m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Single(await read.InventoryMovements.ToListAsync());
        Assert.True(Assert.Single(await read.Payments.ToListAsync()).IsTest);
        Assert.Null((await read.Orders.SingleAsync(order => order.Id == orderId)).CommissionAccruedAt);
        Assert.Empty(await read.Reservations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ServiceCommissionPostgresPreservesServedRatesAndBooksEachWaiterOnlyOnPaidClose()
    {
        await using var fixture = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(fixture);
        await using var db = fixture.Context();
        var sessionId = (await WalkInService(db).OpenAsync(1001, request)).Id;
        var assembly = db.GetService<IMigrationsAssembly>();
        var entry = assembly.Migrations.Single(pair => pair.Key.EndsWith("_AddServedSaleCommission", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(entry.Value, db.Database.ProviderName!);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        var down = generator.Generate(migration.DownOperations);
        foreach (var command in down) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Equal(sessionId, (await db.TableSessions.SingleAsync()).Id);
        var restaurant = await db.Restaurants.SingleAsync();
        restaurant.ServiceFeePercent = 5m;
        var firstWaiter = await db.UserRestaurants.SingleAsync(user => user.UserId == 1001);
        firstWaiter.ServiceFeePercent = null;
        var secondWaiter = await db.UserRestaurants.SingleAsync(user => user.UserId == 1005);
        secondWaiter.ServiceFeePercent = 0m;
        await db.SaveChangesAsync();
        var first = await ServeCommissionFixtureOrderAsync(db, sessionId, 1001, 40m);
        Assert.Equal(5m, (await db.Orders.SingleAsync(order => order.Id == first)).CommissionRatePercent);

        firstWaiter.ServiceFeePercent = 7m;
        await db.SaveChangesAsync();
        var second = await ServeCommissionFixtureOrderAsync(db, sessionId, 1001, 60m);
        await WalkInOrderService(db).MarkServedAsync(1001, sessionId, first);
        var session = await db.TableSessions.SingleAsync();
        session.WaiterUserId = 1005;
        await db.SaveChangesAsync();
        var zero = await ServeCommissionFixtureOrderAsync(db, sessionId, 1005, 10m);
        secondWaiter.ServiceFeePercent = 7m;
        await db.SaveChangesAsync();
        var third = await ServeCommissionFixtureOrderAsync(db, sessionId, 1005, 40m);

        var notPaid = await Assert.ThrowsAsync<BusinessRuleException>(
            () => WalkInService(db, actor: 1003).CompleteAsync(1001, sessionId));
        Assert.Equal(ErrorCode.SessionBillUnpaid, notPaid.Code);
        Assert.False(await db.Orders.AnyAsync(order => order.CommissionAccruedAt != null));

        var billingSession = await new TableSessionRepository(db, new WalkInClock()).GetForBillingAsync(sessionId, true, default);
        var bill = ECafe.Domain.Policies.TableSessionBillingPolicy.Calculate(billingSession!);
        db.Payments.Add(new()
        {
            RestaurantId = 1001, TableSessionId = sessionId, IsManual = true, ManualRequestId = Guid.NewGuid(),
            PaymentMethodId = 4002, PaymentStatusId = 3002, Amount = 100m, BillFingerprint = bill.Fingerprint,
            PaidAt = WalkInNow, CreatedByUserId = 1003
        });
        db.Payments.Add(new()
        {
            RestaurantId = 1001, TableSessionId = sessionId, PaymentMethodId = 4003, PaymentStatusId = 3002,
            Amount = 50m, BillFingerprint = bill.Fingerprint, PaidAt = WalkInNow, CreatedByUserId = 1003,
            ProviderName = "fixture", ProviderRef = Guid.NewGuid().ToString()
        });
        await db.SaveChangesAsync();

        var closeTime = WalkInNow.AddDays(1);
        var manager = WalkInService(db, actor: 1003, clock: new WalkInClock(closeTime));
        await manager.CompleteAsync(1001, sessionId);
        await manager.CompleteAsync(1001, sessionId);
        db.ChangeTracker.Clear();
        var orders = await db.Orders.Where(order => order.TableSessionId == sessionId)
            .Include(order => order.OrderItems).ToDictionaryAsync(order => order.Id);
        Assert.Equal(0m, orders[zero].CommissionRatePercent);
        Assert.Equal(1001, orders[first].CommissionWaiterId);
        Assert.Equal(1001, orders[second].CommissionWaiterId);
        Assert.Equal(1005, orders[third].CommissionWaiterId);
        Assert.All(orders.Values, order => Assert.Equal(closeTime, order.CommissionAccruedAt));
        Assert.False(await db.Orders.AnyAsync(order => order.TableSessionId != sessionId && order.CommissionAccruedAt != null));
        var fees = orders.Values.GroupBy(order => order.CommissionWaiterId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(order =>
                order.OrderItems.Sum(line => line.CommissionBasisAtServing!.Value) * order.CommissionRatePercent!.Value / 100m));
        Assert.Equal(6.20m, fees[1001]);
        Assert.Equal(2.80m, fees[1005]);

        var payment = await db.Payments.SingleAsync(row => !row.IsManual);
        payment.RefundedAt = closeTime.AddDays(1);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(closeTime, (await db.Orders.SingleAsync(order => order.Id == first)).CommissionAccruedAt);

        var repo = new DashboardRepository(db);
        var scope = new DashboardScope(1004, RoleCode.Owner, 1001, false);
        var options = await repo.GetWaiterCommissionFilterOptionsAsync(scope, default);
        Assert.Equal(new[] { 1001, 1005 }, options.SalesWaiters.Select(waiter => waiter.Id).Order().ToArray());
        Assert.Empty(options.PaymentMethodIds);
        Assert.Empty(options.PaymentRecorders);
        var report = new DashboardReportRequest { Kind = "waiter-commission", Period = "today" };
        var day = SettlementReportPeriodPolicy.Resolve(report.Period, null, null, "Asia/Baku", closeTime, 0);
        var data = await repo.GetFinanceReportAsync(scope, day, DashboardReportKind.WaiterCommission, report, false, default);
        Assert.Equal(4, data.Detail!.Rows.Count);
        Assert.Equal(9m, data.OperationalMetrics!.Single(metric => metric.Key == "knownCommissionAmount").Value);
        report.SalesWaiterId = 1005;
        var waiterData = await repo.GetFinanceReportAsync(scope, day, DashboardReportKind.WaiterCommission, report, true, default);
        Assert.Equal(2.80m, waiterData.OperationalMetrics!.Single(metric => metric.Key == "knownCommissionAmount").Value);
        var soldDay = SettlementReportPeriodPolicy.Resolve(report.Period, null, null, "Asia/Baku", WalkInNow, 0);
        Assert.Empty((await repo.GetFinanceReportAsync(scope, soldDay, DashboardReportKind.WaiterCommission, report, false, default)).Detail!.Rows);
        Assert.Empty((await repo.GetFinanceReportAsync(scope with { RestaurantId = 1002 }, day, DashboardReportKind.WaiterCommission, report, false, default)).Detail!.Rows);
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(
            () => repo.GetFinanceReportAsync(scope with { Role = RoleCode.Manager, UserId = 1003 }, day,
                DashboardReportKind.WaiterCommission, report, false, default));
        report.Period = "year";
        var year = SettlementReportPeriodPolicy.Resolve(report.Period, null, null, "Asia/Baku", closeTime, 0);
        var yearly = await repo.GetFinanceReportAsync(scope, year, DashboardReportKind.WaiterCommission, report, false, default);
        Assert.Equal(12, yearly.Months!.Count);

        var blocked = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(down[0].CommandText));
        Assert.Equal("P0001", blocked.SqlState);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    /// <summary>Qiyməti və hazır vəziyyəti fixture-də qurur; təqdimatı və tarixi nüsxəni faktiki xidmətə həvalə edir.</summary>
    private static async Task<int> ServeCommissionFixtureOrderAsync(ECafeDbContext db, int sessionId, int actor, decimal amount)
    {
        (await db.Items.SingleAsync()).BasePrice = amount;
        await db.SaveChangesAsync();
        var service = WalkInOrderService(db, actor);
        var id = (await service.CreateForWaiterAsync(1001, sessionId, Guid.NewGuid(),
            new() { Items = [new() { ItemId = 1001, Quantity = 1 }] })).Order.Id;
        var order = await db.Orders.SingleAsync(row => row.Id == id);
        order.StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Ready);
        order.SentToKitchenAt = WalkInNow;
        order.ReadyAt = WalkInNow;
        await db.SaveChangesAsync();
        await service.MarkServedAsync(1001, sessionId, id);
        return id;
    }

    [StockPostgresFact]
    public async Task WalkInUnpreparedCancellationReleasesStockAndAnEmptyBillClosesWithoutPayment()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        int sessionId;
        await using (var db = f.Context()) sessionId = (await WalkInService(db).OpenAsync(1001, request)).Id;
        await using (var db = f.Context())
        {
            var order = await WalkInOrderService(db).CreateForWaiterAsync(1001, sessionId, Guid.NewGuid(),
                new() { Items = [new() { ItemId = 1001, Quantity = 2 }] });
            await WalkInKitchenDispatch(db).SendAsync(1001, sessionId, order.Order.Id);
            await CancellationService(db).CancelForWaiterAsync(1001, sessionId, order.Order.Id, new("Wrong order"));
            await WalkInService(db).CompleteAsync(1001, sessionId);
        }
        await using var read = f.Context();
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Equal(7002, (await read.TableSessions.SingleAsync()).StatusId);
    }

    [StockPostgresFact]
    public async Task WalkInCompletionIsOwnedAndConcurrentCloseAuditsOnceWithRollbackOnAuditFailure()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        int id;
        int paymentId;
        await using (var db = f.Context())
        {
            id = (await WalkInService(db).OpenAsync(1001, request)).Id;
            var legacy = LegacyTestBillPaymentFixture.Create(1001, id, 7);
            db.Payments.Add(legacy);
            await db.SaveChangesAsync();
            paymentId = legacy.Id;
        }
        await using (var db = f.Context())
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.NotFoundException>(() => WalkInService(db, actor: 1005).CompleteAsync(1001, id));
        await using (var db = f.Context())
            await Assert.ThrowsAsync<InvalidOperationException>(() => WalkInService(db, audit: FailingAudit()).CompleteAsync(1001, id));
        await using (var db = f.Context())
        {
            Assert.Null((await db.TableSessions.SingleAsync()).ClosedAt);
            Assert.Equal(ProviderOperationStatus.Pending, (await db.Payments.SingleAsync()).ProviderStatus);
        }
        await using var a = f.Context();
        await using var b = f.Context();
        var audit = new Mock<IAuditLogService>();
        await Task.WhenAll(WalkInService(a, audit: audit).CompleteAsync(1001, id), WalkInService(b, actor: 1003, audit: audit).CompleteAsync(1001, id))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(audit.Invocations, call => Equals(call.Arguments[1], AuditActions.WalkInTableCompleted));
        await using var verify = f.Context();
        var late = await WalkInBilling(verify).SimulateAsync(id, paymentId, ProviderOperationStatus.Succeeded, default);
        Assert.Equal("Cancelled", late.Status);
        Assert.Null(late.PaidAt);
        Assert.NotNull((await verify.TableSessions.SingleAsync()).ClosedAt);
    }

    [StockPostgresFact]
    public async Task WalkInOwnerCanCompleteWithExistingManagementPermissionWithoutOrderManagement()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        int id;
        await using (var db = f.Context()) id = (await WalkInService(db).OpenAsync(1001, request)).Id;
        await using var owner = f.Context();
        Assert.True(await owner.Set<RolePermission>().AnyAsync(row => row.RoleId == (int)RoleCode.Owner && row.PermissionId == (int)PermissionCode.ManageReservations));
        Assert.False(await owner.Set<RolePermission>().AnyAsync(row => row.RoleId == (int)RoleCode.Owner && row.PermissionId == (int)PermissionCode.ManageOrders));
        Assert.Equal(7002, (await WalkInService(owner, actor: 1004).CompleteAsync(1001, id)).StatusId);
    }

    [StockPostgresFact]
    public async Task WalkInRechecksAReservationCommittedWhileWaitingForTheSharedTableLock()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        await using var owner = f.Context();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        await new TableRepository(owner).AcquireReservationLockAsync(1001, 1001);
        await using var other = f.Context();
        var pending = WalkInService(other).OpenAsync(1001, request);
        await Task.Delay(150);
        Assert.False(pending.IsCompleted);
        owner.Reservations.Add(WalkInReservation(2001, WalkInNow.AddMinutes(10)));
        await owner.SaveChangesAsync();
        await transaction.CommitAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(ErrorCode.TableAlreadyReserved, error.Code);
        await using var read = f.Context();
        Assert.Empty(await read.TableSessions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInRealPendingAndReviewPaymentsCannotBeBypassedByCompletion()
    {
        foreach (var review in new[] { false, true })
        {
            await using var f = await WalkInDatabaseAsync();
            var request = await WalkInRequestAsync(f);
            int sessionId;
            await using (var db = f.Context()) sessionId = (await WalkInService(db).OpenAsync(1001, request)).Id;
            await using (var db = f.Context())
            {
                var payment = LegacyTestBillPaymentFixture.Create(1001, sessionId, 3);
                payment.CreatedByUserId = 1001;
                payment.RequiresRefund = review;
                if (!review)
                {
                    payment.IsTest = false;
                    payment.ProviderName = "fixture-real-provider";
                }
                db.Payments.Add(payment);
                await db.SaveChangesAsync();
            }
            await using (var db = f.Context())
            {
                var error = await Assert.ThrowsAsync<BusinessRuleException>(() => WalkInService(db).CompleteAsync(1001, sessionId));
                Assert.Equal(review ? ErrorCode.SessionBillInvalid : ErrorCode.SessionBillPaymentPending, error.Code);
            }
            await using var read = f.Context();
            Assert.Null((await read.TableSessions.SingleAsync()).ClosedAt);
            var unchanged = await read.Payments.SingleAsync();
            Assert.Equal(StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Pending),
                unchanged.PaymentStatusId);
            Assert.Equal(ProviderOperationStatus.Pending, unchanged.ProviderStatus);
        }
    }

    [StockPostgresFact]
    public async Task WalkInRechecksStaffDeactivationAfterTheTableLock()
    {
        await using var f = await WalkInDatabaseAsync();
        var request = await WalkInRequestAsync(f);
        await using var owner = f.Context();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        await new TableRepository(owner).AcquireReservationLockAsync(1001, 1001);
        await using var other = f.Context();
        var pending = WalkInService(other).OpenAsync(1001, request);
        await Task.Delay(150);
        Assert.False(pending.IsCompleted);
        (await owner.UserRestaurants.SingleAsync(row => row.UserId == 1001)).IsActive = false;
        await owner.SaveChangesAsync();
        await transaction.CommitAsync();
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => pending.WaitAsync(TimeSpan.FromSeconds(20)));
        await using var read = f.Context();
        Assert.Empty(await read.TableSessions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WalkInMigrationKeepsLegacySessionsAndHasDatabaseRequestAndTermsGuards()
    {
        await using var f = await WalkInDatabaseAsync();
        await using var db = f.Context();
        db.TableSessions.Add(new TableSession { Id = 9001, RestaurantId = 1001, TableId = 1001, WaiterUserId = 1001, StatusId = 7001, OpenedAt = WalkInNow });
        await db.SaveChangesAsync();
        var assembly = db.GetService<IMigrationsAssembly>();
        var entry = assembly.Migrations.Single(pair => pair.Key.EndsWith("_WalkInTableSessions", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(entry.Value, db.Database.ProviderName!);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        db.ChangeTracker.Clear();
        var legacy = await db.TableSessions.SingleAsync();
        Assert.Null(legacy.OpeningRequestId);
        Assert.Null(legacy.PeopleCount);
        Assert.Null(legacy.MustVacateAt);
        Assert.False(db.Database.HasPendingModelChanges());
        legacy.PeopleCount = 0;
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal("23514", Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    private static readonly DateTime WalkInNow = new(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>Yalnız yeni lokal fixture-ə gecəyarısını keçən saatlar, qüvvədə olan müqavilə və fərqli xidmət rolları əlavə edir.</summary>
    private static async Task<Database> WalkInDatabaseAsync()
    {
        var f = await Database.CreateAsync(1m);
        try
        {
            await using var db = f.Context();
            var restaurant = await db.Restaurants.SingleAsync();
            restaurant.TimeZone = "Asia/Baku";
            restaurant.ReservationPreBlockMinutes = 30;
            restaurant.TableTurnoverBufferMinutes = 15;
            foreach (var day in Enum.GetValues<DayOfWeek>()) db.Set<RestaurantWorkingHour>().Add(new()
            {
                RestaurantId = 1001, DayOfWeek = day, OpensAt = new(9, 0), ClosesAt = new(3, 0), CloseDayOffset = 1,
                LastReservationArrivalAt = new(23, 0), LastReservationArrivalDayOffset = 0
            });
            db.RestaurantContracts.Add(new() { RestaurantId = 1001, ContractNumber = "walk-in-test", PaymentPolicyId = 1,
                StatusId = StatusIds.Contract(ContractStatus.Active), StartDate = WalkInNow.AddDays(-1) });
            foreach (var (id, role) in new[] { (1003, RoleCode.Manager), (1004, RoleCode.Owner), (1005, RoleCode.Waiter), (1006, RoleCode.Customer) })
            {
                db.Users.Add(new() { Id = id, Name = "Test", Surname = "WalkIn", Email = $"walkin{id}@example.test",
                    Phone = id.ToString(), Password = "test", IsActive = true, RoleId = (int)role });
                if (role != RoleCode.Customer) db.UserRestaurants.Add(new() { Id = id, UserId = id, RestaurantId = 1001, RoleId = (int)role, IsActive = true });
            }
            await db.SaveChangesAsync();
            return f;
        }
        catch { await f.DisposeAsync(); throw; }
    }

    /// <summary>Serverin səhifələnmiş masa variantından dəqiq təhvil vaxtını götürür; test də saxta deadline göndərmir.</summary>
    private static async Task<OpenWalkInTableSessionRequest> WalkInRequestAsync(Database f)
    {
        await using var db = f.Context();
        var table = (await WalkInService(db).GetTablesAsync(1001, 2, new())).Items.Single(row => row.TableId == 1001);
        return new(Guid.NewGuid(), table.TableId, 2, table.MustVacateAt, true);
    }

    /// <summary>Aktiv ofisiantın server kontekstini qurur; digər rol sınaqlarında da tokenə saxta ofisiant rolu yazılır ki, DB yoxlaması ölçülsün.</summary>
    private static IHttpContextAccessor WalkInAccessor(int actor = 1001)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", actor.ToString()), new Claim("restaurantId", "1001"), new Claim(ClaimTypes.Role, "4")], "test"))
        };
        return Mock.Of<IHttpContextAccessor>(value => value.HttpContext == context);
    }

    /// <summary>Real cədvəl/masa kilidlərini və eyni DbContext transaction-ını xidmətə verir; saat və audit idarə ediləndir.</summary>
    private static WalkInTableSessionManager WalkInService(ECafeDbContext db, int actor = 1001, TimeProvider? clock = null, Mock<IAuditLogService>? audit = null)
        => new(WalkInAccessor(actor), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new RestaurantRepository(db),
            new TableRepository(db), new TableSessionRepository(db, clock ?? new WalkInClock()), new UserRestaurantRepository(db),
            new Transactions(db), audit?.Object ?? Mock.Of<IAuditLogService>(), clock ?? new WalkInClock(),
            PackageAccessFixture.For(db, clock ?? new WalkInClock()));

    /// <summary>Paralel açılmalarda uğur və biznes konfliktini iki ayrı nəticə kimi saxlayır.</summary>
    private static async Task<(WaiterTableSessionResponse? Value, BusinessRuleException? Error)> TryWalkInOpenAsync(WalkInTableSessionManager service, OpenWalkInTableSessionRequest request)
    {
        try { return (await service.OpenAsync(1001, request), null); }
        catch (BusinessRuleException error) { return (null, error); }
    }

    /// <summary>Gələcək rezervasiyanın status metadata-sı ilə masa bloklaması və buferi ölçmək üçün sintetik rezervasiya yaradır.</summary>
    private static Reservation WalkInReservation(int id, DateTime at) => new()
        { Id = id, RestaurantId = 1001, TableId = 1001, CustomerUserId = 1006, PeopleCount = 2, ReservedAt = at, NoShowDeadlineAt = at.AddMinutes(15),
            StatusId = StatusIds.Reservation(ReservationStatus.Confirmed) };

    /// <summary>Rezervasiyasız sessiyada mövcud qiymət nüsxəsi, idempotent sifariş və ofisiant xidmət qaydalarını real repository-lərlə işlədir.</summary>
    private static OrderManager WalkInOrderService(ECafeDbContext db, int actor = 1001)
    {
        var limits = Options.Create(new OrderCreationOptions());
        var sessions = new TableSessionRepository(db, new WalkInClock());
        var access = new TableSessionManager(WalkInAccessor(actor), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), sessions, new UserRestaurantRepository(db));
        return new(WalkInAccessor(actor), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new OrderRepository(db), new ItemRepository(db), sessions,
            access, new TableRepository(db), new Transactions(db), Mock.Of<IAuditLogService>(), new CreateWaiterOrderValidator(limits),
            limits, new WalkInClock(), PackageAccessFixture.For(db, new WalkInClock()));
    }

    /// <summary>Ofisiantın göndərməsini həqiqi sessiya girişi və yeni stok rezerv xidməti ilə birləşdirir.</summary>
    private static KitchenOrderManager WalkInKitchenDispatch(ECafeDbContext db)
    {
        var config = new ConfigurationBuilder().Build();
        var access = new TableSessionManager(WalkInAccessor(), Mock.Of<IMapper>(), config, new TableSessionRepository(db, new WalkInClock()), new UserRestaurantRepository(db));
        return new(WalkInAccessor(), Mock.Of<IMapper>(), config, new OrderRepository(db), access, new TableRepository(db), new UserRestaurantRepository(db),
            new Transactions(db), Mock.Of<INotificationService>(), Mock.Of<IAuditLogService>(), new WalkInClock(),
            new OrderStockManager(new RecipeRepository(db), new InventoryItemRepository(db), new InventoryMovementRepository(db), Mock.Of<IInventoryLowStockNotifier>(),
                new BaseRepository<OrderStockReservation>(db), new WalkInClock()));
    }

    /// <summary>Yalnız simulation gateway və Testing runtime ilə real hesablaşmanı sınaqdan keçirir; bank/xarici servis yoxdur.</summary>
    private static TableSessionBillingManager WalkInBilling(ECafeDbContext db)
        => new(WalkInAccessor(), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new TableSessionRepository(db), new BaseRepository<Payment>(db),
            new TableRepository(db), new UserRepository(db), new UserRestaurantRepository(db), new Transactions(db), new SimulationPaymentGateway(),
            new PaymentRuntime(Options.Create(new PaymentOptions()), new("Testing")), new WalkInClock(), Mock.Of<IAuditLogService>(), Mock.Of<INotificationService>());

    private sealed class WalkInClock(DateTime? now = null) : TimeProvider
    {
        /// <summary>Gecə növbəsi və son gəliş cutoff-u sınaqlarını real sistem saatından ayırır.</summary>
        public override DateTimeOffset GetUtcNow() => new(now ?? WalkInNow);
    }
}
