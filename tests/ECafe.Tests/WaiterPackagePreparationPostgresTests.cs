using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.TableSessions.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.InventoryItem;
using ECafe.Infrastructure.Repositories.InventoryMovement;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Recipe;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task WaiterPackagePreparationMigrationKeepsLegacyOrdersOnKitchenRoute()
    {
        await using var fixture = await Database.CreateAsync(1m);
        await using var db = fixture.Context();
        var migration = new AddWaiterOrderPreparationRoute { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.False(await db.Orders.AnyAsync(order => order.UsesWaiterPreparation));
        var row = await db.Orders.SingleAsync(value => value.Id == 1001);
        row.UsesWaiterPreparation = true;
        await db.SaveChangesAsync();
        var guard = generator.Generate(migration.DownOperations, db.Model).First();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(guard.CommandText));
        Assert.Equal("P0001", error.SqlState);
    }

    [StockPostgresFact]
    public async Task WaiterPackagePreparationSeparatesOldKitchenOrdersAndConsumesNewOrderOnce()
    {
        await using var fixture = await Database.CreateAsync(4m);
        await SeedCustomerSessionAsync(fixture);
        int oldOrderId;
        await using (var oldScope = fixture.Context())
        {
            var old = await CustomerSubmitter(oldScope).CreateAsync(1001, Guid.NewGuid(), CustomerRequest());
            oldOrderId = old.Order.Id;
            var sent = await CustomerApprover(oldScope).SendAsync(1001, 1001, oldOrderId);
            Assert.False(sent.UsesWaiterPreparation);
        }
        await using (var setup = fixture.Context())
            await SetOrdersOnlyPackageAsync(setup);

        int newOrderId;
        await using (var submit = fixture.Context())
        {
            var newOrder = await CustomerSubmitter(submit).CreateAsync(1001, Guid.NewGuid(), CustomerRequest());
            newOrderId = newOrder.Order.Id;
            Assert.Equal(2009, newOrder.Order.StatusId);
            await using var read = fixture.Context();
            var view = await CustomerSubmitter(read, asWaiter: true).GetByIdAsync(1001, 1001, newOrderId);
            Assert.True(view.UsesWaiterPreparation);
            Assert.True(view.CanMarkReadyByWaiter);
        }

        await using (var kitchens = fixture.Context())
        {
            var queue = await Service(kitchens).GetQueueAsync(1001, new PaginationFilter());
            Assert.Contains(queue.Items, row => row.Id == oldOrderId);
            Assert.DoesNotContain(queue.Items, row => row.Id == newOrderId);
            await Assert.ThrowsAsync<NotFoundException>(() => Service(kitchens).AcceptAsync(1001, newOrderId));
        }
        await using (var waiters = fixture.Context())
        {
            var wrongRoute = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                CustomerApprover(waiters).SendAsync(1001, 1001, newOrderId));
            Assert.Equal(ErrorCode.OrderCannotSendToKitchen, wrongRoute.Code);
            var oldCannotBeReadyByWaiter = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                WaiterPackageReadyService(waiters).MarkReadyByWaiterAsync(1001, 1001, oldOrderId));
            Assert.Equal(ErrorCode.WaiterOrderCannotMarkReady, oldCannotBeReadyByWaiter.Code);
        }
        await using (var kitchen = fixture.Context())
        {
            await Service(kitchen).AcceptAsync(1001, oldOrderId);
            await Service(kitchen).StartPreparingAsync(1001, oldOrderId);
            await Service(kitchen).MarkReadyAsync(1001, oldOrderId);
        }
        var audit = new Mock<IAuditLogService>();
        await using (var first = fixture.Context(true))
        await using (var second = fixture.Context(true))
        {
            var ready = await Task.WhenAll(
                WaiterPackageReadyService(first, audit.Object).MarkReadyByWaiterAsync(1001, 1001, newOrderId),
                WaiterPackageReadyService(second, audit.Object).MarkReadyByWaiterAsync(1001, 1001, newOrderId))
                .WaitAsync(TimeSpan.FromSeconds(25));
            Assert.All(ready, value =>
            {
                Assert.Equal(2004, value.StatusId);
                Assert.True(value.CanMarkServed);
                Assert.False(value.CanMarkReadyByWaiter);
                Assert.Null(value.SentToKitchenAt);
            });
        }
        audit.Verify(value => value.RecordRestaurantActionAsync(1001, AuditActions.OrderMarkedReady, It.IsAny<object>(),
            AuditEntityTypes.Order, newOrderId, It.IsAny<string?>()), Times.Once());

        await using (var serve = fixture.Context())
            Assert.Equal(2005, (await CustomerSubmitter(serve, asWaiter: true).MarkServedAsync(1001, 1001, newOrderId)).StatusId);
        await using var final = fixture.Context();
        var saved = await final.Orders.SingleAsync(value => value.Id == newOrderId);
        Assert.True(saved.UsesWaiterPreparation);
        Assert.Equal(1001, saved.ReadyByUserId);
        Assert.Null(saved.SentToKitchenAt);
        Assert.NotNull(saved.ServedAt);
        Assert.Equal(2, await final.InventoryMovements.CountAsync());
        Assert.Equal(3m, (await final.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await final.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WaiterPackagePreparationDoesNotOfferReadinessForCustomerOrderWithPayment()
    {
        await using var fixture = await Database.CreateAsync(2m);
        await SeedCustomerSessionAsync(fixture);
        int orderId;
        await using (var setup = fixture.Context())
        {
            await SetOrdersOnlyPackageAsync(setup);
            orderId = (await CustomerSubmitter(setup).CreateAsync(1001, Guid.NewGuid(), CustomerRequest())).Order.Id;
            setup.Payments.Add(new Payment
            {
                RestaurantId = 1001, OrderId = orderId, Amount = 1,
                PaymentMethodId = StatusIds.Build(StatusType.PaymentMethod, (int)PaymentMethod.Online),
                PaymentStatusId = StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Pending),
                ProviderName = "test-provider", ProviderRef = "waiter-readiness-payment"
            });
            await setup.SaveChangesAsync();
        }

        await using var read = fixture.Context();
        var waiter = CustomerSubmitter(read, asWaiter: true);
        var list = await waiter.GetForSessionAsync(1001, 1001, new PaginationFilter());
        Assert.False(Assert.Single(list.Items, row => row.Id == orderId).CanMarkReadyByWaiter);
        Assert.False((await waiter.GetByIdAsync(1001, 1001, orderId)).CanMarkReadyByWaiter);
        var rejected = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            WaiterPackageReadyService(read).MarkReadyByWaiterAsync(1001, 1001, orderId));
        Assert.Equal(ErrorCode.WaiterOrderCannotMarkReady, rejected.Code);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WaiterPackagePreparationRejectsForeignSessionAndRollsBackInsufficientStock()
    {
        await using var fixture = await Database.CreateAsync(0.1m);
        await SeedCustomerSessionAsync(fixture);
        int orderId;
        await using (var setup = fixture.Context())
        {
            await SetOrdersOnlyPackageAsync(setup);
            var created = await CustomerSubmitter(setup, asWaiter: true).CreateForWaiterAsync(1001, 1001, Guid.NewGuid(),
                new CreateWaiterOrderRequest { Items = [new() { ItemId = 1001, Quantity = 2 }] });
            orderId = created.Order.Id;
            Assert.True(created.Order.UsesWaiterPreparation);
            Assert.True(created.Order.CanMarkReadyByWaiter);
        }
        await using (var write = fixture.Context())
        {
            await Assert.ThrowsAsync<NotFoundException>(() => WaiterPackageReadyService(write)
                .MarkReadyByWaiterAsync(1001, 99999, orderId));
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => WaiterPackageReadyService(write)
                .MarkReadyByWaiterAsync(1001, 1001, orderId));
            Assert.Equal(ErrorCode.KitchenOrderStockInsufficient, error.Code);
        }
        await using var check = fixture.Context();
        var order = await check.Orders.SingleAsync(value => value.Id == orderId);
        Assert.Equal(2001, order.StatusId);
        Assert.Null(order.ReadyAt);
        Assert.Null(order.StockReservedAt);
        Assert.Empty(await check.InventoryMovements.ToListAsync());
        Assert.Equal(0.1m, (await check.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    /// <summary>Sınaq filialında paket dəyişir; mövcud sifarişlərin saxlanmış hazırlıq yoluna toxunmur.</summary>
    private static async Task SetOrdersOnlyPackageAsync(ECafeDbContext db)
    {
        var package = new RestaurantPackage { Name = "Waiter preparation test", CurrentVersionNumber = 1, DraftModules = PackageModule.Orders };
        package.Versions.Add(new RestaurantPackageVersion
            { Version = 1, Modules = PackageModule.Orders, PublishedAt = DateTime.UtcNow });
        db.Set<RestaurantPackage>().Add(package);
        var contract = await db.RestaurantContracts.SingleAsync(value => value.RestaurantId == 1001);
        contract.PackageVersion = package.Versions.Single();
        contract.PackageNameSnapshot = package.Name;
        contract.PackageActivatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    /// <summary>Sınaqda ofisiant sessiyasını real stok repository-si və eyni DB tranzaksiyası ilə bağlayır.</summary>
    private static KitchenOrderManager WaiterPackageReadyService(ECafeDbContext db, IAuditLogService? audit = null)
    {
        var http = WalkInAccessor();
        var config = new ConfigurationBuilder().Build();
        var assignments = new UserRestaurantRepository(db);
        var session = new TableSessionManager(http, Mock.Of<IMapper>(), config, new TableSessionRepository(db), assignments);
        var stock = new OrderStockManager(new RecipeRepository(db), new InventoryItemRepository(db), new InventoryMovementRepository(db),
            Mock.Of<IInventoryLowStockNotifier>(), new BaseRepository<OrderStockReservation>(db), TimeProvider.System);
        return new(http, Mock.Of<IMapper>(), config, new OrderRepository(db), session, new TableRepository(db), assignments,
            new Transactions(db), Mock.Of<INotificationService>(), audit ?? Mock.Of<IAuditLogService>(), TimeProvider.System, stock);
    }
}
