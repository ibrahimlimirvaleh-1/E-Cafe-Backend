using System.Security.Claims;
using AutoMapper;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Application.Services.TableSessions.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.InventoryItem;
using ECafe.Infrastructure.Repositories.InventoryMovement;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Recipe;
using ECafe.Infrastructure.Repositories.Reservation;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task ConversionPgDifferentUuidsAndTabsCreateOneReservationOrder()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(ConversionService(a).ConvertAsync(1001, 2001, body, default),
            ConversionService(b).ConvertAsync(1001, 2001, body with { RequestId = Guid.NewGuid() }, default)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, row => !row.IsReplay);
        Assert.Single(results, row => row.IsReplay);
        Assert.Equal(results[0].Context.Conversion!.Order.Id, results[1].Context.Conversion!.Order.Id);
        await using var read = f.Context();
        Assert.Equal(3, await read.Orders.CountAsync());
        Assert.Single(await read.ReservationOrderConversions.ToListAsync());
        Assert.Empty(await read.OrderStockReservations.ToListAsync());
        Assert.Empty(await read.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ConversionPgSameUuidParallelReplayHasOneAppliedResult()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(ConversionService(a).ConvertAsync(1001, 2001, body, default),
            ConversionService(b).ConvertAsync(1001, 2001, body, default)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, row => !row.IsReplay);
        Assert.Equal(results[0].Context.Conversion!.Id, results[1].Context.Conversion!.Id);
    }

    [StockPostgresFact]
    public async Task ConversionPgAuditFailureRollsBackOrderLinesAndBindingTogether()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        var audit = new Mock<IAuditLogService>();
        audit.Setup(row => row.RecordRestaurantActionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("synthetic audit failure"));
        await using (var write = f.Context())
            await Assert.ThrowsAsync<InvalidOperationException>(() => ConversionService(write, audit.Object).ConvertAsync(1001, 2001, body, default));
        await using var read = f.Context();
        Assert.Equal(2, await read.Orders.CountAsync());
        Assert.Equal(2, await read.OrderItems.CountAsync());
        Assert.Empty(await read.ReservationOrderConversions.ToListAsync());
        Assert.Single(await read.ReservationProductConsents.ToListAsync());
        Assert.Single(await read.ReservationSelectionRevisions.ToListAsync());
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task ConversionPgPriceCommittedWhileTheCatalogLockWaitsPreventsCreation()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        await using var edit = f.Context();
        await using var tx = await edit.Database.BeginTransactionAsync();
        (await edit.Items.SingleAsync()).BasePrice = 4;
        await edit.SaveChangesAsync();
        await using var writer = f.Context();
        var pending = ConversionService(writer).ConvertAsync(1001, 2001, body, default);
        await Task.Delay(100);
        Assert.False(pending.IsCompleted);
        await tx.CommitAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(ErrorCode.ConversionConsentChanged, error.Code);
        await using var read = f.Context();
        Assert.Equal(2, await read.Orders.CountAsync());
        Assert.Empty(await read.ReservationOrderConversions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ConversionPgSessionClosureAfterWaitingPreventsFirstCreation()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        await using var block = f.Context();
        await using var tx = await block.Database.BeginTransactionAsync();
        await new TableRepository(block).AcquireReservationLockAsync(1001, 1001);
        await using var writer = f.Context();
        var pending = ConversionService(writer).ConvertAsync(1001, 2001, body, default);
        (await block.TableSessions.SingleAsync()).ClosedAt = DateTime.UtcNow;
        await block.SaveChangesAsync();
        await tx.CommitAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
        await using var read = f.Context();
        Assert.Empty(await read.ReservationOrderConversions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ConversionPgFullCancellationAndClosedSessionCannotUnlockASecondOrder()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        ReservationOrderConversionReceipt first;
        await using (var create = f.Context()) first = await ConversionService(create).ConvertAsync(1001, 2001, body, default);
        await using (var edit = f.Context())
        {
            var order = await edit.Orders.Include(row => row.OrderItems).SingleAsync(row => row.Id == first.Context.Conversion!.Order.Id);
            order.StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Cancelled);
            order.CancelledAt = DateTime.UtcNow;
            foreach (var line in order.OrderItems) { line.CancelledQuantity = line.Quantity; line.LineTotal = 0; }
            (await edit.TableSessions.SingleAsync()).ClosedAt = DateTime.UtcNow;
            (await edit.Items.SingleAsync()).BasePrice = 4;
            await edit.SaveChangesAsync();
        }
        await using var read = f.Context();
        var replay = await ConversionService(read).ConvertAsync(1001, 2001, body with { RequestId = Guid.NewGuid() }, default);
        Assert.True(replay.IsReplay);
        Assert.Equal(first.Context.Conversion!.Order.Id, replay.Context.Conversion!.Order.Id);
        Assert.Equal(first.Context.Conversion.Accepted.Total, replay.Context.Conversion.Accepted.Total);
        Assert.Equal(0, replay.Context.Conversion.Order.Subtotal);
        Assert.Equal(3, await read.Orders.CountAsync());
    }

    [StockPostgresFact]
    public async Task ConversionPgOrdersOnlyOffersWaiterPreparationInsteadOfKitchenDispatch()
    {
        await using var fixture = await ConversionDatabaseAsync();
        await using (var setup = fixture.Context())
            await SetOrdersOnlyPackageAsync(setup);
        var body = await ConversionBodyAsync(fixture);
        int orderId;
        await using (var create = fixture.Context())
        {
            var result = await ConversionService(create).ConvertAsync(1001, 2001, body, default);
            var order = result.Context.Conversion!.Order;
            Assert.True(order.UsesWaiterPreparation);
            Assert.True(order.CanMarkReadyByWaiter);
            Assert.False(result.Context.CanSendToKitchen);
            orderId = order.Id;
        }
        await using (var dispatch = fixture.Context())
        {
            var service = ConversionKitchen(dispatch);
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.SendAsync(1001, 2001, orderId));
        }
        await using (var prepare = fixture.Context())
        {
            var ready = await ConversionKitchen(prepare).MarkReadyByWaiterAsync(1001, 2001, orderId);
            Assert.True(ready.CanMarkServed);
            Assert.Null(ready.SentToKitchenAt);
        }
        await using var replay = fixture.Context();
        var restored = await ConversionService(replay).ConvertAsync(1001, 2001, body, default);
        Assert.True(restored.IsReplay);
        Assert.False(restored.Context.CanSendToKitchen);
        Assert.Equal(orderId, restored.Context.Conversion!.Order.Id);
        Assert.False(restored.Context.Conversion.Order.CanMarkReadyByWaiter);
        Assert.NotNull((await replay.Orders.SingleAsync(order => order.Id == orderId)).ReadyAt);
    }

    [StockPostgresFact]
    public async Task ConversionPgSeparateSendShortageRollsBackAllStockThenSameOrderRetryReservesOnceAndPreparingConsumesOnce()
    {
        await using var f = await ConversionDatabaseAsync();
        var body = await ConversionBodyAsync(f);
        int orderId;
        await using (var db = f.Context())
        {
            var result = await ConversionService(db).ConvertAsync(1001, 2001, body, default);
            Assert.True(result.Context.CanSendToKitchen);
            Assert.False(result.Context.Conversion!.Order.UsesWaiterPreparation);
            orderId = result.Context.Conversion.Order.Id;
            db.InventoryItems.Add(new InventoryItem { Id = 1002, RestaurantId = 1001, Name = "Second ingredient", UnitId = 1, QuantityOnHand = 0.1m, IsActive = true });
            db.Recipes.Add(new Recipe { RestaurantId = 1001, ItemId = 1001, InventoryItemId = 1002, UnitId = 2, Quantity = 250, IsActive = true });
            await db.SaveChangesAsync();
        }
        await using (var failed = f.Context())
            await Assert.ThrowsAsync<BusinessRuleException>(() => ConversionKitchen(failed).SendAsync(1001, 2001, orderId));
        await using (var verify = f.Context())
        {
            Assert.Null((await verify.Orders.SingleAsync(row => row.Id == orderId)).SentToKitchenAt);
            Assert.Empty(await verify.OrderStockReservations.ToListAsync());
            Assert.All(await verify.InventoryItems.ToListAsync(), row => Assert.Equal(0m, row.QuantityReserved));
            (await verify.InventoryItems.SingleAsync(row => row.Id == 1002)).QuantityOnHand = 1;
            await verify.SaveChangesAsync();
        }
        await using (var send = f.Context()) await ConversionKitchen(send).SendAsync(1001, 2001, orderId);
        await using (var replay = f.Context()) await ConversionKitchen(replay).SendAsync(1001, 2001, orderId);
        await using (var verify = f.Context())
        {
            Assert.Equal(2, await verify.OrderStockReservations.CountAsync());
            Assert.All(await verify.InventoryItems.ToListAsync(), row => { Assert.Equal(0.5m, row.QuantityReserved); Assert.Equal(1m, row.QuantityOnHand); });
            Assert.Empty(await verify.InventoryMovements.ToListAsync());
        }
        await using (var kitchen = f.Context()) await Service(kitchen).AcceptAsync(1001, orderId);
        await using (var kitchen = f.Context()) await Service(kitchen).StartPreparingAsync(1001, orderId);
        await using (var kitchen = f.Context()) await Service(kitchen).StartPreparingAsync(1001, orderId);
        await using var final = f.Context();
        Assert.All(await final.InventoryItems.ToListAsync(), row => { Assert.Equal(0m, row.QuantityReserved); Assert.Equal(0.5m, row.QuantityOnHand); });
        Assert.Equal(2, await final.InventoryMovements.CountAsync());
        Assert.Empty(await final.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ConversionPgMigrationOnlyAddsItsImmutableBindingTable()
    {
        await using var f = await ConversionDatabaseAsync();
        await using var db = f.Context();
        var migration = new ECafe.Infrastructure.Migrations.ReservationOrderConversions();
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Equal(2, await db.Orders.CountAsync());
        Assert.Single(await db.ReservationSelectionRevisions.ToListAsync());
        Assert.Empty(await db.ReservationOrderConversions.ToListAsync());
        Assert.Equal(5m, (await db.Reservations.SingleAsync()).DepositAmount);
    }

    /// <summary>GUID-li loopback test bazasina actual waiter ve matching eylesmis reservation sessiyasi elave edir.</summary>
    private static async Task<Database> ConversionDatabaseAsync()
    {
        var f = await ProductOfferDatabaseAsync();
        await using var db = f.Context();
        db.Users.Add(new User { Id = 1003, Name = "Waiter", Surname = "Test", Email = "conversion@example.test", Phone = "1003", Password = "fixture",
            IsActive = true, RoleId = 4, SessionVersion = 1 });
        db.UserRestaurants.Add(new UserRestaurant { UserId = 1003, RestaurantId = 1001, RoleId = 4, IsActive = true });
        db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 1003, SessionId = "conversion-device", TokenHash = "conversion-test", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        var row = await db.Reservations.SingleAsync();
        row.SeatedAt = DateTime.UtcNow;
        row.StatusId = StatusIds.Reservation(ReservationStatus.Seated);
        db.TableSessions.Add(new TableSession { Id = 2001, RestaurantId = 1001, TableId = 1001, ReservationId = 2001,
            CustomerUserId = 1001, WaiterUserId = 1003, OpenedAt = DateTime.UtcNow, StatusId = StatusIds.TableSession(TableSessionStatus.Open) });
        await db.SaveChangesAsync();
        return f;
    }

    /// <summary>Own customer principal ile B-ni real repository-den qebul edib exact C baseline qaytarir.</summary>
    private static async Task<CreateReservationOrderConversionRequest> ConversionBodyAsync(Database f)
    {
        await using var db = f.Context();
        var offer = (await ProductOfferService(db).QuoteAsync(2001, new(Guid.NewGuid(), 1, 0, []), default)).Context.Offer!;
        var consent = await ProductOfferService(db).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        return new(Guid.NewGuid(), 2001, 1, offer.Id, offer.Revision, consent.Consent.Id);
    }

    /// <summary>HTTP yerine yalniz synthetic actual waiter principal yaradilir; DB access/locks/repositories realdir.</summary>
    private static IHttpContextAccessor ConversionAccessor()
    {
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, "1003"), new(ClaimTypes.Role, "4"),
            new(AuthenticationClaimTypes.RestaurantId, "1001"),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "conversion-device")], "test")) };
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "4";
        http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1001";
        return Mock.Of<IHttpContextAccessor>(value => value.HttpContext == http);
    }

    /// <summary>Canli olmayan PG contexte C real transaction ve B service asilligi ile baglanir.</summary>
    private static ReservationOrderConversionManager ConversionService(ECafeDbContext db, IAuditLogService? audit = null,
        IHttpContextAccessor? requestAccessor = null)
    {
        var accessor = requestAccessor ?? ConversionAccessor();
        var permissions = new BaseRepository<RolePermission>(db);
        var sessions = new UserRefreshTokenRepository(db);
        var restaurants = new RestaurantRepository(db);
        var tables = new TableRepository(db);
        var menu = new ItemRepository(db);
        var users = new UserRepository(db);
        var aAccess = new ReservationSelectionAccess(users, sessions, permissions, restaurants, accessor, TimeProvider.System);
        var access = new ReservationProductOfferAccess(aAccess, users, sessions, permissions, accessor, TimeProvider.System);
        var reservations = new ReservationRepository(db);
        var packageAccess = PackageAccessFixture.For(db);
        var b = new ReservationProductOfferManager(reservations, restaurants, tables, menu, new BaseRepository<ReservationSelectionRevision>(db),
            new BaseRepository<ReservationProductOffer>(db), new BaseRepository<ReservationProductConsent>(db), aAccess, access,
            new ReservationProductOfferTerms(menu), new Transactions(db), TimeProvider.System, packageAccess);
        return new(reservations, new OrderRepository(db), new BaseRepository<ReservationOrderConversion>(db), permissions, access, b, sessions,
            restaurants, tables, menu, new Transactions(db), audit ?? Mock.Of<IAuditLogService>(),
            Options.Create(new OrderCreationOptions()), TimeProvider.System, packageAccess);
    }

    /// <summary>C-den yaranmis order ucun hemin real existing send path-ni synthetic waiter principal ile cagirir.</summary>
    private static KitchenOrderManager ConversionKitchen(ECafeDbContext db)
    {
        var accessor = ConversionAccessor();
        var assignments = new UserRestaurantRepository(db);
        var sessionAccess = new TableSessionManager(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new TableSessionRepository(db), assignments);
        var stock = new OrderStockManager(new RecipeRepository(db), new InventoryItemRepository(db), new InventoryMovementRepository(db),
            Mock.Of<IInventoryLowStockNotifier>(), new BaseRepository<OrderStockReservation>(db), TimeProvider.System);
        return new(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new OrderRepository(db), sessionAccess, new TableRepository(db),
            assignments, new Transactions(db), Mock.Of<INotificationService>(), Mock.Of<IAuditLogService>(), TimeProvider.System, stock);
    }
}
