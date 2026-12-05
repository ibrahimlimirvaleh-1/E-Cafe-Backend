using System.Data;
using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.Notification;
using ECafe.Application.DTOs.Order;
using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.TableSessions.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.InventoryItem;
using ECafe.Infrastructure.Repositories.InventoryMovement;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Recipe;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Npgsql;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task SendReservesOnceAndPreparationConsumesTheFrozenRecipeOnce()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        var audit = new Mock<IAuditLogService>();
        await using (var db = f.Context())
        {
            var service = SendService(db, audit);
            var first = await service.SendAsync(1001, 1001, 1001);
            var replay = await service.SendAsync(1001, 1001, 1001);
            Assert.Equal(first.SentToKitchenAt, replay.SentToKitchenAt);
        }
        await using (var db = f.Context())
        {
            var item = await db.InventoryItems.SingleAsync();
            Assert.Equal(1m, item.QuantityOnHand);
            Assert.Equal(0.5m, item.QuantityReserved);
            Assert.Null(item.StockCostValue);
            Assert.Empty(await db.InventoryMovements.ToListAsync());
            var reservation = Assert.Single(await db.OrderStockReservations.ToListAsync());
            Assert.Equal(OrderStockReservationState.Reserved, reservation.State);
            (await db.Recipes.SingleAsync()).Quantity = 950;
            await db.SaveChangesAsync();
        }
        await using (var db = f.Context())
        {
            var service = Service(db);
            await service.AcceptAsync(1001, 1001);
            await service.StartPreparingAsync(1001, 1001);
            await service.StartPreparingAsync(1001, 1001);
        }
        await using var read = f.Context();
        Assert.Equal(0.5m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Equal(-0.5m, Assert.Single(await read.InventoryMovements.ToListAsync()).QuantityChange);
        Assert.Equal(OrderStockReservationState.Consumed, Assert.Single(await read.OrderStockReservations.ToListAsync()).State);
        Assert.Single(audit.Invocations, call => Equals(call.Arguments[1], AuditActions.OrderSentToKitchen));
    }

    [StockPostgresFact]
    public async Task ParallelSendsFromDifferentTablesCannotReserveTheSameLastIngredient()
    {
        await using var f = await UnsentDatabaseAsync(0.75m);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TrySendAsync(SendService(a), 1001), TrySendAsync(SendService(b), 1002))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, error => error == null);
        Assert.Equal(ErrorCode.KitchenOrderStockInsufficient, Assert.Single(results.OfType<BusinessRuleException>()).Code);
        await using var read = f.Context();
        var stock = await read.InventoryItems.SingleAsync();
        Assert.Equal(0.75m, stock.QuantityOnHand);
        Assert.Equal(0.5m, stock.QuantityReserved);
        Assert.Single(await read.OrderStockReservations.ToListAsync());
        Assert.Equal(1, await read.Orders.CountAsync(order => order.SentToKitchenAt != null));
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ParallelSameOrderSendCreatesOnlyOneReservation()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(SendService(a).SendAsync(1001, 1001, 1001), SendService(b).SendAsync(1001, 1001, 1001))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(results[0].SentToKitchenAt, results[1].SentToKitchenAt);
        await using var read = f.Context();
        Assert.Equal(0.5m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Single(await read.OrderStockReservations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CancellationReleasesReservationOnceWithoutReturningPhysicalStock()
    {
        await using var f = await UnsentDatabaseAsync(0.5m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context())
        {
            var service = CancellationService(db);
            await service.CancelForWaiterAsync(1001, 1001, 1001, new("Wrong order"));
            await service.CancelForWaiterAsync(1001, 1001, 1001, new("Wrong order"));
        }
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1002, 1002);
        await using var read = f.Context();
        var stock = await read.InventoryItems.SingleAsync();
        Assert.Equal(0.5m, stock.QuantityOnHand);
        Assert.Equal(0.5m, stock.QuantityReserved);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Equal(OrderStockReservationState.Released, (await read.OrderStockReservations.SingleAsync(row => row.OrderId == 1001)).State);
        Assert.Equal(OrderStockReservationState.Reserved, (await read.OrderStockReservations.SingleAsync(row => row.OrderId == 1002)).State);
    }

    [StockPostgresFact]
    public async Task CancellationCanReleaseFrozenStockEvenIfItsUnitWasSoftDeleted()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context())
        {
            (await db.Units.SingleAsync(unit => unit.Id == 1)).IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using (var db = f.Context())
            await CancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, new("Wrong order"));
        await using var read = f.Context();
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(OrderStockReservationState.Released, (await read.OrderStockReservations.SingleAsync()).State);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CancelAndStartSerializeIntoEitherReleaseOrOneConsumption()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context()) await Service(db).AcceptAsync(1001, 1001);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TryCancelAsync(CancellationService(a)), TryStartAsync(Service(b), 1001))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, error => error == null);
        await using var read = f.Context();
        var reservation = await read.OrderStockReservations.SingleAsync();
        var stock = await read.InventoryItems.SingleAsync();
        Assert.Equal(0m, stock.QuantityReserved);
        if (reservation.State == OrderStockReservationState.Released)
        {
            Assert.Equal(1m, stock.QuantityOnHand);
            Assert.Empty(await read.InventoryMovements.ToListAsync());
        }
        else
        {
            Assert.Equal(OrderStockReservationState.Consumed, reservation.State);
            Assert.Equal(0.5m, stock.QuantityOnHand);
            Assert.Single(await read.InventoryMovements.ToListAsync());
        }
    }

    [StockPostgresFact]
    public async Task SendRacingManualWithdrawalNeverWithdrawsReservedStock()
    {
        await using var f = await UnsentDatabaseAsync(0.75m);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TrySendAsync(SendService(a), 1001), TryManualDecreaseAsync(b))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, error => error == null);
        Assert.Single(results.OfType<BusinessRuleException>());
        await using var read = f.Context();
        var item = await read.InventoryItems.SingleAsync();
        Assert.True(item.QuantityOnHand >= item.QuantityReserved);
        Assert.Equal(0.25m, item.QuantityOnHand - item.QuantityReserved);
    }

    [StockPostgresFact]
    public async Task FailedSendAuditRollsBackReservationAndSentMarker()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => SendService(db, FailingAudit()).SendAsync(1001, 1001, 1001));
        }
        await using var read = f.Context();
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Empty(await read.OrderStockReservations.ToListAsync());
        var order = await read.Orders.SingleAsync(order => order.Id == 1001);
        Assert.Null(order.SentToKitchenAt);
        Assert.Null(order.StockReservedAt);
    }

    [StockPostgresFact]
    public async Task FailedCancellationAuditKeepsTheReservationAndOrderOpen()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => CancellationService(db, FailingAudit())
                .CancelForWaiterAsync(1001, 1001, 1001, new("Wrong order")));
        }
        await using var read = f.Context();
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0.5m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Equal(OrderStockReservationState.Reserved, (await read.OrderStockReservations.SingleAsync()).State);
        Assert.Null((await read.Orders.SingleAsync(order => order.Id == 1001)).CancelledAt);
    }

    [StockPostgresFact]
    public async Task FailedPreparationAuditKeepsFrozenReservationForRetry()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context()) await Service(db).AcceptAsync(1001, 1001);
        await using (var db = f.Context())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, FailingAudit()).StartPreparingAsync(1001, 1001));
        await using (var read = f.Context())
        {
            Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
            Assert.Equal(0.5m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
            Assert.Equal(OrderStockReservationState.Reserved, (await read.OrderStockReservations.SingleAsync()).State);
            Assert.Empty(await read.InventoryMovements.ToListAsync());
        }
        await using var retry = f.Context();
        await Service(retry).StartPreparingAsync(1001, 1001);
    }

    [StockPostgresFact]
    public async Task MissingReservationOnNewOrderFailsClosedInsteadOfRebuildingTheRecipe()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context())
        {
            db.OrderStockReservations.Remove(await db.OrderStockReservations.SingleAsync());
            await db.SaveChangesAsync();
            await Service(db).AcceptAsync(1001, 1001);
        }
        await using (var db = f.Context())
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Service(db).StartPreparingAsync(1001, 1001));
            Assert.Equal(ErrorCode.KitchenOrderStockStateInvalid, error.Code);
        }
        await using var read = f.Context();
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task MigrationPreservesPhysicalStockAndLegacyOrdersWithoutInventingReservations()
    {
        await using var f = await Database.CreateAsync(1m);
        await using var db = f.Context();
        var assembly = db.GetService<IMigrationsAssembly>();
        var entry = assembly.Migrations.Single(pair => pair.Key.EndsWith("_OrderStockReservations", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(entry.Value, db.Database.ProviderName!);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Equal(1m, (await db.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0m, (await db.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.All(await db.Orders.ToListAsync(), order => Assert.Null(order.StockReservedAt));
        // Bu köhnə migration yalnız öz sütunlarını yaradır; sonrakı released_quantity bu sxemin hissəsi deyil.
        Assert.Empty(await db.OrderStockReservations.Select(row => row.Id).ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task FailedSendNotificationRollsBackReservationAndSentMarker()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        var notifications = new Mock<INotificationService>();
        notifications.Setup(service => service.CreateAsync(It.IsAny<CreateNotificationRequest>()))
            .ThrowsAsync(new InvalidOperationException("Notification unavailable"));
        await using (var db = f.Context())
            await Assert.ThrowsAsync<InvalidOperationException>(() => SendService(db, notifications: notifications.Object)
                .SendAsync(1001, 1001, 1001));
        await using var read = f.Context();
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Empty(await read.OrderStockReservations.ToListAsync());
        Assert.Null((await read.Orders.SingleAsync(order => order.Id == 1001)).SentToKitchenAt);
    }

    [StockPostgresFact]
    public async Task ReservedIngredientCannotBeDeactivatedDeletedOrChangedToAnotherUnit()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        foreach (var action in new[] { "deactivate", "delete", "unit", "updateInactive" })
        {
            await using var db = f.Context();
            var service = new ECafe.Application.Services.InventoryItem.Concrete.InventoryItemManager(Accessor(), Mock.Of<IMapper>(),
                new ConfigurationBuilder().Build(), new ECafe.Infrastructure.Repositories.Restaurant.RestaurantRepository(db),
                new InventoryItemRepository(db), new ECafe.Infrastructure.Repositories.Unit.UnitRepository(db), new Transactions(db));
            var error = await Assert.ThrowsAsync<BusinessRuleException>(async () =>
            {
                if (action == "deactivate") await service.DeActivateAsync(1001, 1001);
                else if (action == "delete") await service.DeleteAsync(1001, 1001);
                else await service.UpdateAsync(new ECafe.Application.DTOs.InventoryItem.UpdateInventoryItemRequest
                    { Name = "Flour", UnitId = action == "unit" ? 2 : 1, IsActive = action == "unit" }, 1001, 1001);
            });
            Assert.Equal(ErrorCode.InventoryStockReserved, error.Code);
        }
        await using var read = f.Context();
        var item = await read.InventoryItems.SingleAsync();
        Assert.True(item.IsActive);
        Assert.False(item.IsDeleted);
        Assert.Equal(1, item.UnitId);
        Assert.Equal(0.5m, item.QuantityReserved);
    }

    [StockPostgresFact]
    public async Task InvalidRecipeAndWrongSessionNeverCreateAnyReservation()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using (var db = f.Context())
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.NotFoundException>(() => SendService(db).SendAsync(1001, 1002, 1001));
        await using (var db = f.Context())
        {
            (await db.Recipes.SingleAsync()).IsActive = false;
            await db.SaveChangesAsync();
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => SendService(db).SendAsync(1001, 1001, 1001));
            Assert.Equal(ErrorCode.KitchenOrderRecipeInvalid, error.Code);
        }
        await using var read = f.Context();
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Empty(await read.OrderStockReservations.ToListAsync());
        Assert.All(await read.Orders.ToListAsync(), order => Assert.Null(order.SentToKitchenAt));
    }

    [StockPostgresFact]
    public async Task DatabaseRejectsMoreReservedThanPhysicalStock()
    {
        await using var f = await UnsentDatabaseAsync(1m);
        await using var db = f.Context();
        (await db.InventoryItems.SingleAsync()).QuantityReserved = 1.1m;
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal("23514", Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    /// <summary>Mövcud reseptli fixture-i iki ayrı açıq masa sessiyasında göndərilməmiş sifarişlərə çevirir.</summary>
    private static async Task<Database> UnsentDatabaseAsync(decimal quantity)
    {
        var f = await Database.CreateAsync(quantity);
        await using var db = f.Context();
        foreach (var order in await db.Orders.ToListAsync())
        {
            db.TableSessions.Add(new TableSession { Id = order.Id, RestaurantId = 1001, TableId = order.TableId,
                WaiterUserId = 1001, StatusId = 7001, OpenedAt = DateTime.UtcNow });
            order.TableSessionId = order.Id;
            order.StatusId = 2001;
            order.SentToKitchenAt = null;
            order.AcceptedAt = null;
            order.AcceptedByUserId = null;
        }
        await db.SaveChangesAsync();
        return f;
    }

    /// <summary>Ofisiantın göndərmə axınını real sifariş/stok transaction-ı ilə qurur; sessiya icazəsi mövcud müqavilə üzrə verilir.</summary>
    private static KitchenOrderManager SendService(ECafeDbContext db, Mock<IAuditLogService>? audit = null,
        INotificationService? notifications = null)
    {
        var access = new Mock<ITableSessionService>();
        access.Setup(service => service.GetMyOpenSessionAsync(1001, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int restaurant, int session, CancellationToken _) =>
                new WaiterTableSessionResponse { Id = session, RestaurantId = restaurant, TableId = session });
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("userId", "1001"), new Claim("restaurantId", "1001"), new Claim(ClaimTypes.Role, "4")], "test")) };
        return new KitchenOrderManager(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http),
            Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new OrderRepository(db), access.Object,
            new TableRepository(db), new UserRestaurantRepository(db), new Transactions(db),
            notifications ?? Mock.Of<INotificationService>(), audit?.Object ?? Mock.Of<IAuditLogService>(), TimeProvider.System,
            new OrderStockManager(new RecipeRepository(db), new InventoryItemRepository(db), new InventoryMovementRepository(db),
                Mock.Of<IInventoryLowStockNotifier>(), new BaseRepository<OrderStockReservation>(db), TimeProvider.System));
    }

    /// <summary>Göndərmə yarışında biznes konfliktini saxlayır ki, hər iki transaction-ın nəticəsi yoxlanılsın.</summary>
    private static async Task<Exception?> TrySendAsync(KitchenOrderManager service, int orderId)
    {
        try { await service.SendAsync(1001, orderId, orderId); return null; }
        catch (BusinessRuleException error) { return error; }
    }

    /// <summary>Audit xətasını commit-dən sonra deyil, eyni transaction daxilində yaradır və real rollback-i sınayır.</summary>
    private static Mock<IAuditLogService> FailingAudit()
    {
        var audit = new Mock<IAuditLogService>();
        audit.Setup(service => service.RecordRestaurantActionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string?>())).ThrowsAsync(new InvalidOperationException("Audit unavailable"));
        return audit;
    }
}
