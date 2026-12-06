using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using AutoMapper;
using ECafe.Api.Controllers;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Services;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class WorkspaceOrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PanelOrdersHaveBundledMessagesInAllThreeLanguages()
    {
        var entries = new TranslationBootstrap().Snapshot.Entries;
        var messages = entries.Where(pair => pair.Key.StartsWith("ui.panelOrders.", StringComparison.Ordinal)).ToList();
        Assert.True(messages.Count >= 70);
        Assert.All(messages, pair =>
        {
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Az));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.En));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Ru));
        });
        foreach (var key in new[] { "title", "restaurant", "sessionBill", "original", "cancelled", "remaining", "denied" })
            Assert.Contains("ui.panelOrders." + key, entries.Keys);
    }

    [Fact]
    public void EndpointIsAuthenticatedReadOnlyAndUsesExistingReportPermissionWithoutGrantingOrderMutations()
    {
        var controller = typeof(WorkspaceOrderController);
        Assert.Contains(controller.GetCustomAttributes<AuthorizeAttribute>(), attribute => attribute.GetType() == typeof(AuthorizeAttribute));
        Assert.Equal($"Permission:{(int)PermissionCode.ViewReports}", controller.GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        var cache = controller.GetCustomAttribute<ResponseCacheAttribute>()!;
        Assert.True(cache.NoStore);
        Assert.Equal(ResponseCacheLocation.None, cache.Location);
        var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.Equal(3, actions.Length);
        Assert.All(actions, action => Assert.NotNull(action.GetCustomAttribute<HttpGetAttribute>()));
    }

    [Fact]
    public void DatesUseRestaurantCalendarAndExclusiveUpperBound()
    {
        var filter = WorkspaceOrderFilterFactory.Create(new() { From = new(2026, 12, 5), To = new(2026, 12, 5) }, "Asia/Baku", Now);
        Assert.Equal(new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc), filter.StartUtc);
        Assert.Equal(filter.StartUtc.AddDays(1), filter.EndUtc);
        var defaultFilter = WorkspaceOrderFilterFactory.Create(new(), "Asia/Baku", Now);
        Assert.Equal(30, (defaultFilter.EndUtc - defaultFilter.StartUtc).TotalDays);
        Assert.Equal(new DateTime(2026, 12, 6, 20, 0, 0, DateTimeKind.Utc), defaultFilter.EndUtc);
        var dst = WorkspaceOrderFilterFactory.Create(new() { From = new(2026, 3, 29), To = new(2026, 3, 29) }, "Europe/Berlin", Now);
        Assert.Equal(23, (dst.EndUtc - dst.StartUtc).TotalHours);
    }

    [Theory]
    [InlineData("Asia/Baku")] [InlineData("Azerbaijan Standard Time")]
    [InlineData("Europe/Berlin")] [InlineData("not-a-real-zone")] [InlineData(null)]
    public void BrowserTimeZoneMatchesTheExistingRestaurantTimeCalculation(string? zone)
    {
        var browserZone = RestaurantTimeZoneConverter.GetIanaTimeZoneId(zone);
        Assert.True(TimeZoneInfo.FindSystemTimeZoneById(browserZone).HasIanaId || browserZone == "UTC");
        var expected = RestaurantTimeZoneConverter.ToRestaurantLocalTime(Now, zone);
        var actual = RestaurantTimeZoneConverter.ToRestaurantLocalTime(Now, browserZone);
        Assert.Equal(expected.Offset, actual.Offset);
        Assert.Equal(expected.DateTime, actual.DateTime);
    }

    [Theory]
    [InlineData(-1, -1, 1, 20)]
    [InlineData(2, 10000, 2, 50)]
    [InlineData(int.MaxValue, 1, int.MaxValue, 1)]
    public void PaginationIsBounded(int page, int size, int expectedPage, int expectedSize)
    {
        var filter = WorkspaceOrderFilterFactory.Create(new() { PageNumber = page, PageSize = size }, "Asia/Baku", Now);
        Assert.Equal(expectedPage, filter.PageNumber);
        Assert.Equal(expectedSize, filter.PageSize);
    }

    [Theory]
    [InlineData(1999, null, null)]
    [InlineData(null, 0, null)]
    [InlineData(null, 100, null)]
    [InlineData(null, null, 0)]
    [InlineData(2000, null, null)]
    public void UnknownStatusSourceAndInvalidTableAreRejected(int? status, int? source, int? table)
        => Assert.Throws<BadRequestException>(() => WorkspaceOrderFilterFactory.Create(new()
            { StatusId = status, SourceId = source, TableId = table }, "Asia/Baku", Now));

    [Fact]
    public void PartialReversedOversizedAndUnboundedDateRequestsAreRejected()
    {
        foreach (var request in new WorkspaceOrderRequest[]
        {
            new() { From = new(2026, 12, 1) }, new() { To = new(2026, 12, 1) },
            new() { From = new(2026, 12, 6), To = new(2026, 12, 5) },
            new() { From = new(2026, 1, 1), To = new(2026, 12, 5) },
            new() { From = DateOnly.MaxValue, To = DateOnly.MaxValue },
            new() { Search = new string('x', 101) }, new() { StatusGroup = "unknown" }
        }) Assert.Throws<BadRequestException>(() => WorkspaceOrderFilterFactory.Create(request, "Asia/Baku", Now));
    }

    [Theory]
    [InlineData(RoleCode.Waiter)] [InlineData(RoleCode.Kitchen)] [InlineData(RoleCode.Customer)]
    public async Task NonManagementRolesNeverReachTheGeneralOrdersQuery(RoleCode role)
    {
        var repository = new Mock<IWorkspaceOrderRepository>(MockBehavior.Strict);
        var manager = Manager(repository.Object, role);
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetPageAsync(1, new(), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetByIdAsync(1, 1, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetRestaurantsAsync(new(), default));
        Assert.Empty(repository.Invocations);
    }

    [Fact]
    public async Task SelectedRestaurantContextCannotBeOverriddenByAnotherAssignedId()
    {
        var repo = new Mock<IWorkspaceOrderRepository>(MockBehavior.Strict);
        await Assert.ThrowsAsync<ForbiddenException>(() => Manager(repo.Object, RoleCode.Owner).GetPageAsync(2, new(), default));
        Assert.Empty(repo.Invocations);
    }

    [Fact]
    public async Task RevocationDuringReadDiscardsThePageInsteadOfReturningStaleAccess()
    {
        var repo = new Mock<IWorkspaceOrderRepository>();
        repo.SetupSequence(repository => repository.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Asia/Baku").ReturnsAsync((string?)null);
        repo.Setup(repository => repository.GetPageAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<WorkspaceOrderFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PaginatedList<WorkspaceOrderListItem>([new() { Id = 1 }], 1, 1, 20));
        await Assert.ThrowsAsync<ForbiddenException>(() => Manager(repo.Object, RoleCode.Owner).GetPageAsync(1, new(), default));
    }

    [Theory]
    [InlineData(RoleCode.Owner, 102)] [InlineData(RoleCode.Manager, 103)] [InlineData(RoleCode.SuperAdmin, 101)]
    public async Task LiveManagementRolesCanReadCancelledQuantitiesWithoutWriting(RoleCode role, int user)
    {
        await using var db = await DatabaseAsync();
        var repo = new WorkspaceOrderRepository(db);
        var page = await repo.GetPageAsync(new(user, role, 1), Filter(), default);
        Assert.Equal(2, page.TotalCount);
        var row = Assert.Single(page.Items, item => item.Id == 1);
        Assert.Equal(3, row.OriginalQuantity);
        Assert.Equal(1, row.CancelledQuantity);
        Assert.Equal(2, row.RemainingQuantity);
        Assert.Equal(19m, row.Subtotal);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Empty(await db.Payments.ToListAsync());
        Assert.Empty(await db.InventoryMovements.ToListAsync());
    }

    [Fact]
    public async Task RepositoryFiltersBeforePaginationAndOverflowPageRemainsEmpty()
    {
        await using var db = await DatabaseAsync();
        var repo = new WorkspaceOrderRepository(db);
        var scope = new WorkspaceOrderScope(102, RoleCode.Owner, 1);
        var first = await repo.GetPageAsync(scope, Filter() with { PageSize = 1 }, default);
        var second = await repo.GetPageAsync(scope, Filter() with { PageSize = 1, PageNumber = 2 }, default);
        Assert.Equal(2, first.Items[0].Id);
        Assert.Equal(1, second.Items[0].Id);
        Assert.Equal(2, first.TotalCount);
        Assert.True(first.HasNextPage);
        Assert.Single((await repo.GetPageAsync(scope, Filter() with { StatusGroup = "completed" }, default)).Items);
        Assert.Single((await repo.GetPageAsync(scope, Filter() with { StatusId = 2003, Search = "garden", SourceId = 2, TableId = 11 }, default)).Items);
        Assert.Single((await repo.GetPageAsync(scope, Filter() with { Search = "#1" }, default)).Items);
        Assert.Empty((await repo.GetPageAsync(scope, Filter() with { Search = "%" }, default)).Items);
        Assert.Empty((await repo.GetPageAsync(scope, Filter() with { PageNumber = int.MaxValue }, default)).Items);
        Assert.Null(await repo.GetByIdAsync(scope, 3, default));
        Assert.Null(await repo.GetByIdAsync(scope, 5, default));
    }

    [Fact]
    public async Task RestaurantOptionsArePagedAndCannotExposeAnotherRestaurantsMetadata()
    {
        await using var db = await DatabaseAsync();
        var repo = new WorkspaceOrderRepository(db);
        var scope = new WorkspaceOrderScope(102, RoleCode.Owner, 1);
        var page = await repo.GetRestaurantsAsync(scope, new(), default);
        Assert.Equal(1, Assert.Single(page.Items).Id);
        Assert.Empty((await repo.GetRestaurantsAsync(scope, new() { RestaurantId = 2 }, default)).Items);
        var admin = scope with { UserId = 101, Role = RoleCode.SuperAdmin };
        var second = await repo.GetRestaurantsAsync(admin, new() { PageSize = 1, PageNumber = 2 }, default);
        Assert.Equal(2, second.TotalCount);
        Assert.Equal(2, Assert.Single(second.Items).Id);
        Assert.Equal(2, Assert.Single((await repo.GetRestaurantsAsync(admin, new() { Search = "two" }, default)).Items).Id);
        Assert.Empty((await repo.GetRestaurantsAsync(scope with { Role = RoleCode.Waiter }, new(), default)).Items);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData("assignment")] [InlineData("user")] [InlineData("restaurant")] [InlineData("role")] [InlineData("admin")]
    public async Task LiveRevocationsAreCheckedEvenWhenClaimsHaveNotChanged(string change)
    {
        await using var db = await DatabaseAsync();
        var scope = new WorkspaceOrderScope(change == "admin" ? 101 : 102, change == "admin" ? RoleCode.SuperAdmin : RoleCode.Owner, 1);
        if (change == "assignment") (await db.UserRestaurants.SingleAsync(row => row.UserId == 102)).IsActive = false;
        if (change == "user") (await db.Users.SingleAsync(row => row.Id == 102)).IsActive = false;
        if (change == "restaurant") (await db.Restaurants.SingleAsync(row => row.Id == 1)).IsActive = false;
        if (change == "role") (await db.UserRestaurants.SingleAsync(row => row.UserId == 102)).RoleId = 4;
        if (change == "admin") (await db.Users.SingleAsync(row => row.Id == 101)).RoleId = 5;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new WorkspaceOrderRepository(db);
        Assert.Null(await repo.GetTimeZoneAsync(scope, default));
        Assert.Empty((await repo.GetPageAsync(scope, Filter(), default)).Items);
        Assert.Null(await repo.GetByIdAsync(scope, 1, default));
    }

    [Fact]
    public async Task DetailUsesSnapshotsAndNeverExposesMutationFlagsOrProviderSecrets()
    {
        await using var db = await DatabaseAsync();
        var result = await Manager(new WorkspaceOrderRepository(db), RoleCode.Owner, 102).GetByIdAsync(1, 1, default);
        Assert.Equal(19, result.Order.Subtotal);
        Assert.Equal(2, result.Items[0].Quantity);
        Assert.Equal(1, result.Items[0].CancelledQuantity);
        Assert.Equal(12, result.Items[0].UnitPrice);
        Assert.Null(result.Bill);
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var field in new[] { "providerRef", "checkoutKey", "canCancel", "canMarkServed", "password", "ingredientCost" })
            Assert.DoesNotContain(field, json);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task PaymentBelongsToTheWholeTableSessionNotAnIndividualOrder(bool paid)
    {
        var order = new Order { Id = 1, RestaurantId = 1, TableId = 11, TableSessionId = 9, StatusId = 2005,
            Table = new Table { Id = 11, TableNo = 1 }, ServedAt = Now.UtcDateTime,
            OrderItems = [new OrderItem { Id = 1, NameSnapshot = "Latte", Quantity = 2, CancelledQuantity = 1,
                UnitPriceSnapshot = 12, LineTotal = 12 }] };
        var sibling = new Order { Id = 2, RestaurantId = 1, TableId = 11, TableSessionId = 9, StatusId = 2005,
            ServedAt = Now.UtcDateTime, OrderItems = [new OrderItem { Id = 2, NameSnapshot = "Tea", Quantity = 1,
                UnitPriceSnapshot = 5, LineTotal = 5 }] };
        var session = new TableSession { Id = 9, RestaurantId = 1, TableId = 11, StatusId = 7001,
            Orders = [order, sibling], Payments = [new Payment { Id = 1, RestaurantId = 1, TableSessionId = 9,
                Amount = 3, CurrencyCode = "AZN", ProviderName = "test", ProviderRef = "private-provider-reference",
                PaidAt = paid ? Now.UtcDateTime : null,
                PaymentStatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)(paid ? PaymentStatus.Paid : PaymentStatus.Pending)) }] };
        var repo = new Mock<IWorkspaceOrderRepository>();
        repo.Setup(repository => repository.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>())).ReturnsAsync("Asia/Baku");
        repo.Setup(repository => repository.GetByIdAsync(It.IsAny<WorkspaceOrderScope>(), 1, It.IsAny<CancellationToken>())).ReturnsAsync(order);
        var sessions = new Mock<ITableSessionRepository>();
        sessions.Setup(repository => repository.GetForBillingAsync(9, false, It.IsAny<CancellationToken>())).ReturnsAsync(session);
        var response = await Manager(repo.Object, RoleCode.Owner, sessions: sessions.Object).GetByIdAsync(1, 1, default);
        Assert.Equal(12, response.Order.Subtotal);
        Assert.Equal(17, response.Bill!.TotalAmount);
        Assert.Equal(paid ? 3 : 0, response.Bill.PaidAmount);
        Assert.Equal(paid ? 14 : 17, response.Bill.RemainingAmount);
        Assert.Equal(!paid, response.Bill.HasPendingPayment);
        Assert.DoesNotContain("private-provider-reference", JsonSerializer.Serialize(response));
        Assert.Equal(3, session.Payments.Single().Amount);
        Assert.Equal(1, order.OrderItems.Single().CancelledQuantity);
    }

    /// <summary>Saxta HTTP kontekstinde aktiv restoran ve rol claim-lerini qurur; xarici servis cagrisi yaratmir.</summary>
    private static WorkspaceOrderManager Manager(IWorkspaceOrderRepository repository, RoleCode role, int user = 102,
        ITableSessionRepository? sessions = null)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", user.ToString()), new Claim(ClaimTypes.Role, ((int)role).ToString()),
            new Claim("restaurantIds", "1,2"), new Claim("restaurantId", "1")], "test")) };
        http.Request.Headers["X-Active-Restaurant-Id"] = "1";
        var clock = new Mock<TimeProvider>(); clock.Setup(provider => provider.GetUtcNow()).Returns(Now);
        return new(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), Mock.Of<IMapper>(),
            new ConfigurationBuilder().Build(), repository, sessions ?? Mock.Of<ITableSessionRepository>(), clock.Object);
    }

    /// <summary>Bir gunluk UTC araligi ile yalniz test sifarislerini secir.</summary>
    private static WorkspaceOrderFilter Filter() => new(Now.UtcDateTime.AddDays(-1), Now.UtcDateTime.AddDays(1), 1, 20, null, null, null, null);

    /// <summary>Iki restoranli izole yaddaş bazasinda silinmis ve yanlis elaqeli setirleri de yaradir.</summary>
    private static async Task<ECafeDbContext> DatabaseAsync()
    {
        var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Restaurants.AddRange(new Restaurant { Id = 1, Name = "One", Location = "Baku", Phone = "1", IsActive = true, TimeZone = "Asia/Baku" },
            new Restaurant { Id = 2, Name = "Two", Location = "Baku", Phone = "2", IsActive = true, TimeZone = "Asia/Baku" });
        for (var id = 101; id <= 103; id++)
            db.Users.Add(new User { Id = id, RoleId = id - 100, IsActive = true, Name = "Test", Surname = "Test",
                Email = $"workspace{id}@example.test", Phone = id.ToString(), Password = "not-a-real-password" });
        db.UserRestaurants.AddRange(new UserRestaurant { Id = 1, RestaurantId = 1, UserId = 102, RoleId = 2, IsActive = true },
            new UserRestaurant { Id = 2, RestaurantId = 1, UserId = 103, RoleId = 3, IsActive = true });
        var table = new Table { Id = 11, RestaurantId = 1, TableNo = 6, Name = "Garden", IsActive = true };
        var other = new Table { Id = 21, RestaurantId = 2, TableNo = 2, IsActive = true };
        db.Tables.AddRange(table, other);
        for (var id = 1; id <= 5; id++)
            db.Orders.Add(new Order { Id = id, RestaurantId = id == 3 ? 2 : 1, Table = id is 3 or 5 ? other : table,
                OpenedAt = Now.UtcDateTime, SourceId = 2, StatusId = id == 2 ? 2006 : 2003, IsDeleted = id == 4,
                OrderItems = id == 1 ? [new OrderItem { Id = 11, NameSnapshot = "Latte", Quantity = 2, CancelledQuantity = 1,
                    UnitPriceSnapshot = 12, LineTotal = 12 }, new OrderItem { Id = 12, NameSnapshot = "Americano", Quantity = 1,
                    UnitPriceSnapshot = 7, LineTotal = 7 }] : [] });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return db;
    }
}
