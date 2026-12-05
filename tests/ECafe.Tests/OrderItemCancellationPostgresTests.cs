using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Mappings;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.InventoryItem;
using ECafe.Infrastructure.Repositories.InventoryMovement;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Recipe;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task SelectedCancellationReducesOnlyOneProductAndItsBillWithoutInventoryConsumption()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        var request = SelectedRequest();
        await using (var db = f.Context())
        {
            var response = await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, request);
            Assert.Equal(6m, response.Subtotal);
            Assert.Equal(2001, response.StatusId);
            Assert.Equal(1, response.Items.First().CancelledQuantity);
            Assert.Equal(0, response.Items.Last().CancelledQuantity);
        }
        await using var read = f.Context();
        Assert.Equal(2m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Single(await read.Set<OrderItemCancellation>().ToListAsync());
        Assert.Equal(6m, TableSessionBillingPolicy.Calculate(await read.TableSessions.Include(row => row.Orders).ThenInclude(row => row.OrderItems)
            .SingleAsync(row => row.Id == 1001)).TotalAmount);
        Assert.Empty(await read.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task SelectedCancellationReleasesOnlyItsFrozenReservationAndPreparationConsumesTheRest()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context())
        {
            Assert.Equal(0.75m, (await db.InventoryItems.SingleAsync()).QuantityReserved);
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        }
        await using (var db = f.Context())
        {
            Assert.Equal(0.5m, (await db.InventoryItems.SingleAsync()).QuantityReserved);
            (await db.Recipes.SingleAsync()).Quantity = 9999;
            await db.SaveChangesAsync();
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        await using var read = f.Context();
        Assert.Equal(1.5m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Equal(-0.5m, await read.InventoryMovements.SumAsync(row => row.QuantityChange));
        Assert.Equal(1, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).ConsumedQuantitySnapshot);
    }

    [StockPostgresFact]
    public async Task SelectedCancellationBeforeSendDoesNotRequireTheCancelledProductRecipeLater()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest(2));
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        await using var read = f.Context();
        Assert.Equal(-0.25m, Assert.Single(await read.InventoryMovements.ToListAsync()).QuantityChange);
        Assert.Equal(0, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).ConsumedQuantitySnapshot);
    }

    [StockPostgresFact]
    public async Task FullyReleasedIngredientCannotBlockTheRemainingProductsWhenItIsDeactivated()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            db.Items.Add(new Item { Id = 1101, RestaurantId = 1001, CategoryId = 1001, Name = "Other product", BasePrice = 3,
                IsActive = true, IsAvailable = true, StatusId = 5001 });
            db.InventoryItems.Add(new ECafe.Domain.Entities.InventoryItem { Id = 1101, RestaurantId = 1001, UnitId = 1,
                Name = "Other ingredient", IsActive = true, QuantityOnHand = 2 });
            db.Recipes.Add(new Recipe { RestaurantId = 1001, ItemId = 1101, InventoryItemId = 1101, UnitId = 1, Quantity = 0.25m, IsActive = true });
            (await db.OrderItems.SingleAsync(row => row.Id == 1101)).ItemId = 1101;
            await db.SaveChangesAsync();
            await SendService(db).SendAsync(1001, 1001, 1001);
        }
        await using (var db = f.Context()) await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest(2));
        await using (var db = f.Context())
        {
            var releasedIngredient = await db.InventoryItems.SingleAsync(row => row.Id == 1001);
            releasedIngredient.IsActive = false; releasedIngredient.IsDeleted = true;
            await db.SaveChangesAsync();
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        await using var read = f.Context();
        var consumption = Assert.Single(await read.InventoryMovements.ToListAsync());
        Assert.Equal(1101, consumption.InventoryItemId);
        Assert.Equal(-0.25m, consumption.QuantityChange);
        Assert.Equal(2m, (await read.InventoryItems.IgnoreQueryFilters().SingleAsync(row => row.Id == 1001)).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task ParallelSameKeyCancelsOnceAndChangedQuantityConflicts()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        var request = SelectedRequest();
        var audit = new Mock<IAuditLogService>();
        await using var a = f.Context(); await using var b = f.Context();
        await Task.WhenAll(ItemCancellationService(a, audit: audit).CancelForWaiterAsync(1001, 1001, 1001, request),
            ItemCancellationService(b, audit: audit).CancelForWaiterAsync(1001, 1001, 1001, request)).WaitAsync(TimeSpan.FromSeconds(20));
        await using var read = f.Context();
        Assert.Equal(1, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
        Assert.Single(await read.Set<OrderItemCancellation>().ToListAsync());
        Assert.Single(audit.Invocations);
        Assert.Equal(ErrorCode.OrderItemCancellationConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            ItemCancellationService(read).CancelForWaiterAsync(1001, 1001, 1001, request with { Items = [new(1001, 2)] }))).Code);
    }

    [StockPostgresFact]
    public async Task ParallelDifferentKeysCannotCancelMoreThanTheOriginalProductQuantity()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using var a = f.Context(); await using var b = f.Context();
        var results = await Task.WhenAll(TrySelectedAsync(ItemCancellationService(a), SelectedRequest(2)),
            TrySelectedAsync(ItemCancellationService(b), SelectedRequest(2))).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, error => error == null);
        Assert.Equal(ErrorCode.OrderItemCancellationInvalid, Assert.Single(results.OfType<BusinessRuleException>()).Code);
        await using var read = f.Context();
        Assert.Equal(2, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
        Assert.Equal(3m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
    }

    [StockPostgresFact]
    public async Task SelectedCancellationAuditFailureRollsBackCounterBillRequestAndReservation()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context()) await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ItemCancellationService(db, audit: FailingAudit()).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest()));
        await using var read = f.Context();
        Assert.Equal(0, (await read.OrderItems.SingleAsync(row => row.Id == 1001)).CancelledQuantity);
        Assert.Equal(0.75m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Empty(await read.Set<OrderItemCancellation>().ToListAsync());
        Assert.Equal(9m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
    }

    [StockPostgresFact]
    public async Task PreparingSelectedRequestDoesNotChangeAnythingUntilKitchenDecisionAndReturnsOnlySelectedConsumption()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        var request = SelectedRequest();
        await using (var db = f.Context())
        {
            var pending = await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, request);
            Assert.Equal(9m, pending.Subtotal);
            Assert.Equal(0, pending.Items.First().CancelledQuantity);
            Assert.Single(pending.CancellationRequest!.Items!);
        }
        await using (var db = f.Context())
        {
            var preview = await RequestService(db, true).GetStockReturnPreviewAsync(1001, 1001);
            Assert.Equal(0.25m, Assert.Single(preview.Ingredients).ConsumedQuantity);
            var result = await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Unused selected ingredients", true));
            Assert.Equal(2003, result.StatusId);
            Assert.Equal(1, result.Items.First().CancelledQuantity);
            await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Replay", true));
        }
        await using var read = f.Context();
        Assert.Equal(1.5m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0.25m, Assert.Single(await read.InventoryMovements.Where(row => row.MovementTypeId == 6).ToListAsync()).QuantityChange);
        Assert.Equal(6m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        Assert.Empty(await read.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreparingSelectionRejectionAndFailedApprovalKeepTheOriginalBillAndStock()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        }
        await using (var db = f.Context()) await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RequestService(db, true, FailingAudit()).DecideAsync(1001, 1001, new(true, "Rollback", true)));
        await using (var db = f.Context()) await RequestService(db, true).DecideAsync(1001, 1001, new(false, "Already in use"));
        await using var read = f.Context();
        Assert.Equal(9m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        Assert.Equal(1.25m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await read.InventoryMovements.Where(row => row.MovementTypeId == 6).ToListAsync());
        Assert.All(await read.OrderItems.ToListAsync(), row => Assert.Equal(0, row.CancelledQuantity));
    }

    [StockPostgresFact]
    public async Task SelectedCancellationCannotBypassSessionOwnershipLiveRoleOrClosedService()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.NotFoundException>(() => ItemCancellationService(db).CancelForWaiterAsync(1001, 1002, 1001, SelectedRequest()));
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() => ItemCancellationService(db, actor: 1002).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest()));
            (await db.UserRestaurants.SingleAsync(row => row.UserId == 1001)).IsActive = false;
            await db.SaveChangesAsync();
        }
        await using (var db = f.Context()) await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.ForbiddenException>(() =>
            ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest()));
        await using var read = f.Context();
        Assert.Empty(await read.Set<OrderItemCancellation>().ToListAsync());
    }

    [StockPostgresFact]
    public async Task SelectedCancellationIsBlockedByPendingPaymentAndRefundReview()
    {
        foreach (var review in new[] { false, true })
        {
            await using var f = await ItemCancellationDatabaseAsync();
            await using (var db = f.Context())
            {
                db.Payments.Add(new Payment { RestaurantId = 1001, TableSessionId = 1001, Amount = 9, BillFingerprint = new string('A', 64),
                    PaymentMethodId = 4003, PaymentStatusId = 3001, RequiresRefund = review });
                await db.SaveChangesAsync();
            }
            await using (var db = f.Context())
            {
                var error = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                    ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest()));
                Assert.Equal(review ? ErrorCode.SessionBillInvalid : ErrorCode.SessionBillPaymentPending, error.Code);
            }
            await using var read = f.Context();
            Assert.Empty(await read.Set<OrderItemCancellation>().ToListAsync());
            Assert.Equal(9m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        }
    }

    [StockPostgresFact]
    public async Task SelectedCancellationCannotChangeReadyServedOrClosedOrders()
    {
        foreach (var phase in new[] { 2004, 2005, 2006, 7002 })
        {
            await using var f = await ItemCancellationDatabaseAsync();
            await using (var db = f.Context())
            {
                if (phase == 7002)
                {
                    var session = await db.TableSessions.SingleAsync(row => row.Id == 1001);
                    session.StatusId = 7002; session.ClosedAt = DateTime.UtcNow;
                }
                else (await db.Orders.SingleAsync(row => row.Id == 1001)).StatusId = phase;
                await db.SaveChangesAsync();
            }
            await using (var db = f.Context()) await Assert.ThrowsAsync<BusinessRuleException>(() =>
                ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest()));
            await using var read = f.Context();
            Assert.Empty(await read.Set<OrderItemCancellation>().ToListAsync());
            Assert.All(await read.OrderItems.ToListAsync(), row => Assert.Equal(0, row.CancelledQuantity));
        }
    }

    [StockPostgresFact]
    public async Task CustomerSelectionRequiresOwnSessionAndWaiterForwardBeforeKitchenDecision()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            db.Users.Add(new User { Id = 1003, Name = "Customer", Surname = "Test", Email = "selected@example.test", Phone = "1003",
                Password = "test", IsActive = true, RoleId = 5 });
            (await db.TableSessions.SingleAsync(row => row.Id == 1001)).CustomerUserId = 1003;
            await db.SaveChangesAsync();
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
        }
        await using (var db = f.Context())
        {
            await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.NotFoundException>(() =>
                ItemCancellationService(db, actor: 1003, customer: true).CancelForCustomerAsync(1002, 1002, SelectedRequest()));
            var result = await ItemCancellationService(db, actor: 1003, customer: true).CancelForCustomerAsync(1001, 1001, SelectedRequest());
            Assert.Equal((int)OrderCancellationRequestStatus.AwaitingWaiter, result.CancellationRequest!.StatusId);
        }
        await using (var db = f.Context())
        {
            var projected = await CustomerOrderTrackingMapper.ProjectOrders(db.Orders.Where(row => row.Id == 1001)).SingleAsync();
            Assert.Equal(1, Assert.Single(projected.CancellationRequest!.Items!).Quantity);
            Assert.Equal(9m, projected.Subtotal);
            await Assert.ThrowsAsync<BusinessRuleException>(() => RequestService(db, true).DecideAsync(1001, 1001, new(true, "Too early")));
        }
        await using (var db = f.Context()) await RequestService(db, false).ForwardAsync(1001, 1001, 1001);
        await using (var db = f.Context()) await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Confirmed", false));
        await using var read = f.Context();
        var response = await CustomerOrderTrackingMapper.ProjectOrders(read.Orders.Where(row => row.Id == 1001)).SingleAsync();
        Assert.Equal(1, response.Items.First().CancelledQuantity);
        Assert.Equal(6m, response.Subtotal);
        Assert.Equal(1.25m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task SameIdempotencyKeyCannotBeReusedOnAnotherTable()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        var request = SelectedRequest();
        await using (var db = f.Context()) await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, request);
        await using (var db = f.Context())
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => ItemCancellationService(db).CancelForWaiterAsync(1001, 1002, 1002,
                request with { Items = [new(1002, 1)] }));
            Assert.Equal(ErrorCode.OrderItemCancellationConflict, error.Code);
        }
        await using var read = f.Context();
        Assert.Single(await read.Set<OrderItemCancellation>().ToListAsync());
        Assert.Equal(0, (await read.OrderItems.SingleAsync(row => row.Id == 1002)).CancelledQuantity);
    }

    [StockPostgresFact]
    public async Task SuccessiveSelectionsAndFinalLegacyCancellationReleaseTheReservationExactlyOnce()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context()) await SendService(db).SendAsync(1001, 1001, 1001);
        await using (var db = f.Context()) await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        await using (var db = f.Context()) await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        await using (var db = f.Context()) await CancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, new("Cancel remaining product"));
        await using var read = f.Context();
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Equal(2m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(2007, (await read.Orders.SingleAsync(row => row.Id == 1001)).StatusId);
        Assert.All(await read.OrderStockReservations.ToListAsync(), row => Assert.Equal(row.Quantity, row.ReleasedQuantity));
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task RepeatedSmallReservationReleasesKeepTheLastUnitAndCloseWithoutRoundingDrift()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            (await db.Recipes.SingleAsync()).Quantity = 0.0005m;
            await db.SaveChangesAsync();
            await SendService(db).SendAsync(1001, 1001, 1001);
        }
        await using (var db = f.Context()) await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        await using (var db = f.Context())
        {
            var row = await db.OrderStockReservations.SingleAsync(row => row.OrderItemId == 1001);
            Assert.True(row.Quantity - row.ReleasedQuantity > 0);
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        }
        await using var read = f.Context();
        var closed = await read.OrderStockReservations.SingleAsync(row => row.OrderItemId == 1001);
        Assert.Equal(closed.Quantity, closed.ReleasedQuantity);
        Assert.Equal(await read.OrderStockReservations.Where(row => row.OrderItemId == 1101).SumAsync(row => row.Quantity),
            (await read.InventoryItems.SingleAsync()).QuantityReserved);
    }

    [StockPostgresFact]
    public async Task SelectedUnusedIngredientReturnReducesOnlyItsOriginalCostShare()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var db = f.Context())
        {
            (await db.InventoryItems.SingleAsync()).StockCostValue = 20;
            await db.SaveChangesAsync();
            await SendService(db).SendAsync(1001, 1001, 1001);
            await Service(db).AcceptAsync(1001, 1001);
            await Service(db).StartPreparingAsync(1001, 1001);
            await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        }
        await using (var db = f.Context()) await RequestService(db, true).DecideAsync(1001, 1001, new(true, "Unused", true));
        await using var read = f.Context();
        Assert.Equal(15m, (await read.InventoryItems.SingleAsync()).StockCostValue);
        Assert.Equal(5m, await read.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.IngredientCostSnapshot));
        Assert.Equal(2.5m, Assert.Single(await read.InventoryMovements.Where(row => row.MovementTypeId == 6).ToListAsync()).CostAmount);
    }

    [StockPostgresFact]
    public async Task PartialCancellationMigrationPreservesLegacyTotalsAndRejectsHistoryLosingDowngrade()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using var db = f.Context();
        var assembly = db.GetService<IMigrationsAssembly>();
        var entry = assembly.Migrations.Single(pair => pair.Key.EndsWith("_OrderItemPartialCancellations", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(entry.Value, db.Database.ProviderName!);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        db.ChangeTracker.Clear();
        Assert.Equal(9m, await db.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        Assert.All(await db.OrderItems.ToListAsync(), row => { Assert.Equal(0, row.CancelledQuantity); Assert.Null(row.ConsumedQuantitySnapshot); });
        Assert.False(db.Database.HasPendingModelChanges());
        await ItemCancellationService(db).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        var first = generator.Generate(migration.DownOperations).First();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(first.CommandText));
        Assert.Single(await db.Set<OrderItemCancellation>().ToListAsync());
        Assert.Equal(6m, await db.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE ops.order_items SET cancelled_quantity = quantity + 1 WHERE id = 1001"));
    }

    /// <summary>Həqiqi fixture-ə ikinci məhsul sətri əlavə edir; canlı baza və istifadəçi ayarlarına müraciət etmir.</summary>
    private static async Task<Database> ItemCancellationDatabaseAsync()
    {
        var f = await UnsentDatabaseAsync(2m);
        await using var db = f.Context();
        db.OrderItems.Add(new() { Id = 1101, OrderId = 1001, ItemId = 1001, NameSnapshot = "Second meal", Quantity = 1,
            UnitPrice = 3, UnitPriceSnapshot = 3, LineTotal = 3 });
        await db.SaveChangesAsync();
        return f;
    }

    /// <summary>Eyni ilkin məhsul üçün hər müstəqil sınaqda yeni açarlı seçim yaradır.</summary>
    private static CancelOrderItemsRequest SelectedRequest(int quantity = 1) => new(Guid.NewGuid(), "Guest changed mind", [new(1001, quantity)]);

    /// <summary>Yeni seçilmiş ləğv xidmətini real repository, stok xidməti və PostgreSQL transaction-ı ilə qurur.</summary>
    private static OrderItemCancellationManager ItemCancellationService(ECafeDbContext db, int actor = 1001, Mock<IAuditLogService>? audit = null, bool customer = false)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", actor.ToString()), new Claim("restaurantId", "1001"), new Claim(ClaimTypes.Role, customer ? "5" : "4")], "test")) };
        return new(Mock.Of<IHttpContextAccessor>(value => value.HttpContext == http), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            new OrderRepository(db), new TableSessionRepository(db), new TableRepository(db), new UserRepository(db), new UserRestaurantRepository(db),
            new OrderItemCancellationRepository(db), new OrderStockManager(new RecipeRepository(db), new InventoryItemRepository(db),
                new InventoryMovementRepository(db), Mock.Of<IInventoryLowStockNotifier>(), new BaseRepository<OrderStockReservation>(db), TimeProvider.System),
            new Transactions(db), audit?.Object ?? Mock.Of<IAuditLogService>(), Mock.Of<INotificationService>(), TimeProvider.System);
    }

    /// <summary>Paralel seçimin uğur və biznes konfliktini ayrıca saxlayır.</summary>
    private static async Task<Exception?> TrySelectedAsync(OrderItemCancellationManager service, CancelOrderItemsRequest request)
    {
        try { await service.CancelForWaiterAsync(1001, 1001, 1001, request); return null; }
        catch (BusinessRuleException error) { return error; }
    }
}
