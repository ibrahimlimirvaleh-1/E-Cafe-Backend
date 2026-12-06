using System.Security.Claims;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.TableSession;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task WorkspaceSessionCanCloseWhileTheOrderStaysServedAndItsPaymentIsReadSeparately()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        var closedAt = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        await using (var seed = f.Context())
        {
            await AddWorkspaceActorsAsync(seed);
            var order = await seed.Orders.SingleAsync(row => row.Id == 1001);
            order.StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served);
            order.ServedAt = closedAt.AddMinutes(-5);
            order.ClosedAt = null;
            await seed.SaveChangesAsync();
        }
        await using var read = f.Context();
        var manager = WorkspaceService(read);
        var before = await manager.GetByIdAsync(1001, 1001, default);
        Assert.Equal(7001, before.Session!.StatusId);
        Assert.Null(before.Session.ClosedAt);
        Assert.Equal(9m, before.Bill!.RemainingAmount);
        await using (var close = f.Context())
        {
            var session = await new TableSessionRepository(close).GetForBillingAsync(1001, true, default);
            Assert.NotNull(session);
            session.StatusId = StatusIds.TableSession(TableSessionStatus.Closed);
            session.ClosedAt = closedAt;
            close.Payments.Add(new Payment { RestaurantId = 1001, TableSessionId = 1001, Amount = 9,
                PaymentMethodId = 4002, PaymentStatusId = 3002, PaidAt = closedAt, CurrencyCode = "AZN",
                ProviderName = "isolated-test", ProviderRef = "private-provider-reference", IsTest = true,
                BillFingerprint = TableSessionBillingPolicy.Calculate(session).Fingerprint });
            await close.SaveChangesAsync();
        }
        var after = await manager.GetByIdAsync(1001, 1001, default);
        Assert.Equal(7002, after.Session!.StatusId);
        Assert.Equal(closedAt, after.Session.ClosedAt);
        Assert.Equal(2005, after.Order.StatusId);
        Assert.Equal(closedAt.AddMinutes(-5), after.Order.ServedAt);
        Assert.Null(after.Order.ClosedAt);
        Assert.Equal(9m, after.Bill!.TotalAmount);
        Assert.Equal(9m, after.Bill.PaidAmount);
        Assert.Equal(0m, after.Bill.RemainingAmount);
        Assert.DoesNotContain("private-provider-reference", JsonSerializer.Serialize(after));
        Assert.Empty(read.ChangeTracker.Entries());
        Assert.Equal(9m, (await read.Payments.SingleAsync()).Amount);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WorkspaceSourcesUseLiveRestaurantAccessWithoutRequiringANewActiveContractOrMutatingHistory()
    {
        await using var f = await Database.CreateAsync(1);
        await using (var seed = f.Context()) await AddWorkspaceActorsAsync(seed);
        await using var read = f.Context();
        var manager = WorkspaceService(read);
        Assert.Empty(await read.RestaurantContracts.ToListAsync());
        Assert.Equal(new[] { 1, 2 }, (await manager.GetSourcesAsync(1001, default)).Select(source => source.Id));
        await using (var revoke = f.Context())
        {
            (await revoke.UserRestaurants.SingleAsync(assignment => assignment.UserId == 1091)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetSourcesAsync(1001, default));
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Empty(read.ChangeTracker.Entries());
    }

    [StockPostgresFact]
    public async Task WorkspaceRestaurantOptionsUseLiveSqlScopeAndDoNotTruncateToTheCurrentBranch()
    {
        await using var f = await Database.CreateAsync(1);
        await using (var seed = f.Context())
        {
            await AddWorkspaceActorsAsync(seed);
            seed.Restaurants.Add(new Restaurant { Id = 1092, Name = "Second branch", Location = "Baku", Phone = "1092", IsActive = true });
            seed.UserRestaurants.Add(new UserRestaurant { Id = 1092, UserId = 1091, RestaurantId = 1092, RoleId = 2, IsActive = true });
            await seed.SaveChangesAsync();
        }
        await using var db = f.Context();
        var repo = new WorkspaceOrderRepository(db);
        var scope = new WorkspaceOrderScope(1091, RoleCode.Owner, 1001);
        var page = await repo.GetRestaurantsAsync(scope, new() { PageSize = 1 }, default);
        Assert.Equal(2, page.TotalCount);
        Assert.True(page.HasNextPage);
        var next = await repo.GetRestaurantsAsync(scope, new() { PageSize = 1, PageNumber = 2 }, default);
        Assert.NotEqual(page.Items[0].Id, next.Items[0].Id);
        Assert.Equal(1092, Assert.Single((await repo.GetRestaurantsAsync(scope, new() { RestaurantId = 1092 }, default)).Items).Id);
        Assert.Empty((await repo.GetRestaurantsAsync(scope, new() { Search = "not found" }, default)).Items);
        await using (var revoke = f.Context())
        {
            (await revoke.UserRestaurants.SingleAsync(row => row.Id == 1092)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        Assert.Empty((await repo.GetRestaurantsAsync(scope, new() { RestaurantId = 1092 }, default)).Items);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [StockPostgresFact]
    public async Task WorkspaceListExecutesRealSqlWithServerFiltersPaginationAndNoTrackedOrWrittenState()
    {
        await using var f = await Database.CreateAsync(1);
        await using (var seed = f.Context())
        {
            await AddWorkspaceActorsAsync(seed);
            var first = await seed.Orders.Include(order => order.OrderItems).SingleAsync(order => order.Id == 1001);
            first.OpenedAt = DateTime.UtcNow.AddHours(-1);
            first.OrderItems.First().CancelledQuantity = 1;
            first.OrderItems.First().LineTotal = 3;
            await seed.SaveChangesAsync();
        }
        await using var db = f.Context();
        var repo = new WorkspaceOrderRepository(db);
        var scope = new WorkspaceOrderScope(1091, RoleCode.Owner, 1001);
        var filter = WorkspaceOrderFilterFactory.Create(new() { PageSize = 1 }, "Asia/Baku", DateTimeOffset.UtcNow);
        var firstPage = await repo.GetPageAsync(scope, filter, default);
        Assert.Equal(2, firstPage.TotalCount);
        Assert.Equal(1002, Assert.Single(firstPage.Items).Id);
        var next = await repo.GetPageAsync(scope, filter with { PageNumber = 2 }, default);
        var row = Assert.Single(next.Items);
        Assert.Equal(1001, row.Id);
        Assert.Equal(2, row.OriginalQuantity);
        Assert.Equal(1, row.CancelledQuantity);
        Assert.Equal(1, row.RemainingQuantity);
        Assert.Equal(3, row.Subtotal);
        Assert.Single((await repo.GetPageAsync(scope, filter with { Search = "#1001", StatusId = 2002, SourceId = 2, TableId = 1001 }, default)).Items);
        Assert.Empty((await repo.GetPageAsync(scope, filter with { Search = "%_'; DROP TABLE orders;--" }, default)).Items);
        Assert.Empty((await repo.GetPageAsync(scope, filter with { PageNumber = int.MaxValue }, default)).Items);
        Assert.Null(await repo.GetByIdAsync(scope with { RestaurantId = 1002 }, 1001, default));
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Empty(await db.Payments.ToListAsync());
        Assert.Empty(await db.InventoryMovements.ToListAsync());
        Assert.Equal(1m, (await db.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task WorkspaceOldClaimsCannotReadAfterCommittedAssignmentOrAccountRevocation()
    {
        await using var f = await Database.CreateAsync(1);
        await using (var seed = f.Context()) await AddWorkspaceActorsAsync(seed);
        await using var read = f.Context();
        var repo = new WorkspaceOrderRepository(read);
        var scope = new WorkspaceOrderScope(1091, RoleCode.Owner, 1001);
        Assert.NotNull(await repo.GetTimeZoneAsync(scope, default));
        await using (var revoke = f.Context())
        {
            (await revoke.UserRestaurants.SingleAsync(row => row.UserId == 1091)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        Assert.Null(await repo.GetTimeZoneAsync(scope, default));
        Assert.Null(await repo.GetByIdAsync(scope, 1001, default));
        var filter = WorkspaceOrderFilterFactory.Create(new(), "Asia/Baku", DateTimeOffset.UtcNow);
        Assert.Empty((await repo.GetPageAsync(scope, filter, default)).Items);
        await using (var revoke = f.Context())
        {
            (await revoke.Users.SingleAsync(user => user.Id == 1090)).RoleId = (int)RoleCode.Customer;
            await revoke.SaveChangesAsync();
        }
        Assert.Null(await repo.GetByIdAsync(new(1090, RoleCode.SuperAdmin, 1001), 1001, default));
        Assert.Empty(read.ChangeTracker.Entries());
    }

    [StockPostgresFact]
    public async Task WorkspaceDetailKeepsCancellationSnapshotsAndUsesExistingSessionBillWithoutProviderSecrets()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var write = f.Context())
        {
            await AddWorkspaceActorsAsync(write);
            await SendService(write).SendAsync(1001, 1001, 1001);
            await ItemCancellationService(write).CancelForWaiterAsync(1001, 1001, 1001, SelectedRequest());
        }
        await using var db = f.Context();
        var response = await WorkspaceService(db).GetByIdAsync(1001, 1001, default);
        var latte = response.Items.First(line => line.Id == 1001);
        Assert.Equal(2, latte.Quantity);
        Assert.Equal(1, latte.CancelledQuantity);
        Assert.Equal(6, response.Order.Subtotal);
        Assert.Equal(6, response.Bill!.TotalAmount);
        Assert.Equal(6, response.Bill.RemainingAmount);
        Assert.False(response.Bill.RequiresReview);
        var json = JsonSerializer.Serialize(response);
        Assert.DoesNotContain("ProviderRef", json);
        Assert.DoesNotContain("CheckoutKey", json);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task WorkspaceDetailReportsInvalidBillForReviewRatherThanInventingMoney()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using (var seed = f.Context())
        {
            await AddWorkspaceActorsAsync(seed);
            (await seed.OrderItems.SingleAsync(line => line.Id == 1001)).LineTotal = 1;
            await seed.SaveChangesAsync();
        }
        await using var db = f.Context();
        var response = await WorkspaceService(db).GetByIdAsync(1001, 1001, default);
        Assert.True(response.Bill!.RequiresReview);
        Assert.Null(response.Bill.TotalAmount);
        Assert.Null(response.Bill.RemainingAmount);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [StockPostgresFact]
    public async Task WorkspaceClosedAndActiveGroupsAreFilteredInSqlAcrossAllPages()
    {
        await using var f = await Database.CreateAsync(1);
        await using (var seed = f.Context())
        {
            await AddWorkspaceActorsAsync(seed);
            (await seed.Orders.SingleAsync(order => order.Id == 1001)).StatusId = 2006;
            await seed.SaveChangesAsync();
        }
        await using var db = f.Context();
        var repo = new WorkspaceOrderRepository(db);
        var scope = new WorkspaceOrderScope(1091, RoleCode.Owner, 1001);
        var filter = WorkspaceOrderFilterFactory.Create(new() { PageSize = 1 }, "Asia/Baku", DateTimeOffset.UtcNow);
        Assert.Equal(1001, Assert.Single((await repo.GetPageAsync(scope, filter with { StatusGroup = "completed" }, default)).Items).Id);
        Assert.Equal(1002, Assert.Single((await repo.GetPageAsync(scope, filter with { StatusGroup = "active" }, default)).Items).Id);
        Assert.Empty((await repo.GetPageAsync(scope, filter with { StatusGroup = "cancelled" }, default)).Items);
        Assert.Empty((await repo.GetPageAsync(scope, filter with { StatusGroup = "completed", StatusId = 2002 }, default)).Items);
    }

    /// <summary>Yalniz bu test bazasina canli admin ve sahibkar hesablari elave edir; real hesab ve acar istifade etmir.</summary>
    private static async Task AddWorkspaceActorsAsync(ECafeDbContext db)
    {
        foreach (var id in new[] { 1090, 1091 })
            db.Users.Add(new User { Id = id, RoleId = id == 1090 ? 1 : 2, Name = "Workspace", Surname = "Test",
                Email = $"workspace{id}@example.test", Phone = id.ToString(), Password = "not-real", IsActive = true });
        db.UserRestaurants.Add(new UserRestaurant { Id = 1091, UserId = 1091, RestaurantId = 1001, RoleId = 2, IsActive = true });
        await db.SaveChangesAsync();
    }

    /// <summary>Real repository ve hesab oxuyucusunu saxta HTTP sahibkar kontekstinde birlesdirir.</summary>
    private static WorkspaceOrderManager WorkspaceService(ECafeDbContext db)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", "1091"), new Claim(ClaimTypes.Role, "2"), new Claim("restaurantId", "1001")], "test")) };
        return new(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), Mock.Of<IMapper>(),
            new ConfigurationBuilder().Build(), new WorkspaceOrderRepository(db), new TableSessionRepository(db), TimeProvider.System,
            new TextLocalizer(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), new TranslationBootstrap()));
    }
}
