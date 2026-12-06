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
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Domain.Services;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.TableSession;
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
    public void DetailSessionAndSettlementStatesHaveBundledMessagesInAllThreeLanguages()
    {
        var entries = new TranslationBootstrap().Snapshot.Entries;
        foreach (var key in new[] { "session.open", "session.closed", "session.cancelled", "session.unknown",
            "session.absent", "sessionOpenedAt", "sessionClosedAt", "settlement", "payment.unavailable",
            "payment.review", "payment.pending", "payment.notRequired", "payment.partial", "payment.unpaid", "payment.settled" })
        {
            var message = entries["ui.orderDetailState." + key];
            Assert.False(string.IsNullOrWhiteSpace(message.Az));
            Assert.False(string.IsNullOrWhiteSpace(message.En));
            Assert.False(string.IsNullOrWhiteSpace(message.Ru));
        }
    }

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
        Assert.Equal(4, actions.Length);
        Assert.All(actions, action => Assert.NotNull(action.GetCustomAttribute<HttpGetAttribute>()));
    }

    [Theory]
    [InlineData("az", "Müştəri", "Ofisiant")]
    [InlineData("en", "Customer", "Waiter")]
    [InlineData("ru", "Клиент", "Официант")]
    public async Task SourceMetadataComesFromTheCreationCapabilityCatalogAndUsesTheRequestDictionary(string language, string customer, string waiter)
    {
        var repository = new Mock<IWorkspaceOrderRepository>();
        repository.Setup(repo => repo.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>())).ReturnsAsync("Asia/Baku");
        var sources = await Manager(repository.Object, RoleCode.Owner, language: language).GetSourcesAsync(1, default);
        Assert.Equal(OrderCreationCapabilities.All.Select(capability => capability.SourceId), sources.Select(source => source.Id));
        Assert.Equal(OrderCreationCapabilities.All.Select(capability => capability.Code), sources.Select(source => source.Code));
        Assert.Equal(new[] { customer, waiter }, sources.Select(source => source.Name));
        var json = JsonSerializer.SerializeToElement(sources, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(JsonValueKind.Array, json.ValueKind);
        Assert.Equal(new[] { "id", "code", "name" }, json[0].EnumerateObject().Select(property => property.Name));
        Assert.DoesNotContain(sources, source => source.Id is 3 or 4);
        repository.Verify(repo => repo.GetTimeZoneAsync(It.Is<WorkspaceOrderScope>(scope => scope.RestaurantId == 1 && scope.Role == RoleCode.Owner),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(RoleCode.SuperAdmin)] [InlineData(RoleCode.Owner)] [InlineData(RoleCode.Manager)]
    public async Task ManagementMetadataDescribesSupportedCreatorsNotNewPermissionsForTheViewer(RoleCode role)
    {
        var repository = new Mock<IWorkspaceOrderRepository>();
        repository.Setup(repo => repo.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>())).ReturnsAsync("Asia/Baku");
        var sources = await Manager(repository.Object, role).GetSourcesAsync(1, default);
        Assert.Equal(new[] { 1, 2 }, sources.Select(source => source.Id));
        Assert.Equal(new[] { RoleCode.Customer, RoleCode.Waiter }, OrderCreationCapabilities.All.Select(source => source.CreatorRole));
        Assert.False(OrderCreationCapabilities.SupportsSource((int)OrderSource.System));
        Assert.False(OrderCreationCapabilities.SupportsSource((int)OrderSource.Admin));
    }

    [Fact]
    public async Task SourceMetadataDoesNotSurviveACommittedAccessRevocation()
    {
        var repository = new Mock<IWorkspaceOrderRepository>();
        repository.SetupSequence(repo => repo.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Asia/Baku").ReturnsAsync((string?)null);
        await Assert.ThrowsAsync<ForbiddenException>(() => Manager(repository.Object, RoleCode.Owner).GetSourcesAsync(1, default));
    }

    [Theory]
    [InlineData(1)] [InlineData(2)]
    public void SourceFilterAcceptsOnlyEntriesAdvertisedByTheSharedCreationCatalog(int id)
    {
        Assert.True(OrderCreationCapabilities.SupportsSource(id));
        Assert.Equal(id, WorkspaceOrderFilterFactory.Create(new() { SourceId = id }, "Asia/Baku", Now).SourceId);
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(3)] [InlineData(4)] [InlineData(100)]
    public void InactiveOrUnknownSourceCannotBeInjectedThroughTheQuery(int id)
        => Assert.Throws<BadRequestException>(() => WorkspaceOrderFilterFactory.Create(new() { SourceId = id }, "Asia/Baku", Now));

    [Fact]
    public async Task LegacySystemAndAdminFactsRemainVisibleWithoutBecomingCreationCapabilities()
    {
        await using var db = await DatabaseAsync();
        (await db.Orders.SingleAsync(order => order.Id == 1)).SourceId = (int)OrderSource.System;
        (await db.Orders.SingleAsync(order => order.Id == 2)).SourceId = (int)OrderSource.Admin;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new WorkspaceOrderRepository(db);
        var rows = await repo.GetPageAsync(new(102, RoleCode.Owner, 1), Filter(), default);
        Assert.Equal(new[] { 4, 3 }, rows.Items.Select(row => row.SourceId));
        var manager = Manager(repo, RoleCode.Owner, 102);
        Assert.Equal(3, (await manager.GetByIdAsync(1, 1, default)).Order.SourceId);
        Assert.Equal(new[] { 1, 2 }, (await manager.GetSourcesAsync(1, default)).Select(source => source.Id));
        Assert.Empty(await db.Payments.ToListAsync());
        Assert.Empty(await db.InventoryMovements.ToListAsync());
        Assert.Empty(db.ChangeTracker.Entries());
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
        await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetSourcesAsync(1, default));
        Assert.Empty(repository.Invocations);
    }

    [Fact]
    public async Task SelectedRestaurantContextCannotBeOverriddenByAnotherAssignedId()
    {
        var repo = new Mock<IWorkspaceOrderRepository>(MockBehavior.Strict);
        await Assert.ThrowsAsync<ForbiddenException>(() => Manager(repo.Object, RoleCode.Owner).GetPageAsync(2, new(), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => Manager(repo.Object, RoleCode.Owner).GetSourcesAsync(2, default));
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
        Assert.Null(result.Session);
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

    [Theory]
    [InlineData(7001, 2005)] [InlineData(7002, 2005)] [InlineData(7003, 2005)] [InlineData(7002, 2006)]
    public async Task SessionLifecycleIsIndependentOfTheOrderStatusAndPayment(int sessionStatus, int orderStatus)
    {
        var data = DetailSessionData();
        data.Order.StatusId = orderStatus;
        data.Session.StatusId = sessionStatus;
        data.Session.ClosedAt = sessionStatus == 7001 ? null : Now.UtcDateTime;
        var result = await Manager(data.Orders.Object, RoleCode.Owner, sessions: data.Sessions.Object).GetByIdAsync(1, 1, default);
        Assert.Equal(new WorkspaceOrderSessionResponse(9, sessionStatus, Now.UtcDateTime.AddHours(-1), data.Session.ClosedAt), result.Session);
        Assert.Equal(orderStatus, result.Order.StatusId);
        Assert.Equal(Now.UtcDateTime, result.Order.ServedAt);
        Assert.Null(result.Order.ClosedAt);
        Assert.Equal(12m, result.Bill!.RemainingAmount);
        Assert.Equal(0m, result.Bill.PaidAmount);
        data.Sessions.Verify(repository => repository.GetForBillingAsync(9, false, It.IsAny<CancellationToken>()), Times.Once);
        var json = JsonSerializer.SerializeToElement(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(new[] { "id", "statusId", "openedAt", "closedAt" }, json.GetProperty("session").EnumerateObject().Select(property => property.Name));
    }

    [Theory]
    [InlineData("unpaid")] [InlineData("partial")] [InlineData("paid")] [InlineData("pending")]
    [InlineData("review")] [InlineData("invalid")] [InlineData("zero")] [InlineData("deposit")]
    public async Task SessionSummaryPreservesExistingBillingForEveryPaymentState(string state)
    {
        var data = DetailSessionData();
        if (state == "zero") data.Order.OrderItems.Single().UnitPriceSnapshot = data.Order.OrderItems.Single().LineTotal = 0;
        if (state == "invalid") data.Order.OrderItems.Single().LineTotal = 1;
        if (state is "partial" or "paid" or "pending" or "review")
            data.Session.Payments.Add(new Payment
            {
                Id = 91, RestaurantId = 1, TableSessionId = 9, Amount = state == "partial" ? 3 : 12,
                CurrencyCode = "AZN", ProviderName = "test", ProviderRef = "withheld-test-reference",
                PaidAt = state == "pending" ? null : Now.UtcDateTime, RequiresRefund = state == "review",
                PaymentStatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus,
                    (int)(state == "pending" ? PaymentStatus.Pending : PaymentStatus.Paid))
            });
        if (state == "deposit")
        {
            data.Order.ReservationId = data.Session.ReservationId = 90;
            data.Session.Reservation = new Reservation { Id = 90, RestaurantId = 1, DepositAmount = 20,
                Payments = [new Payment { Id = 92, ReservationId = 90, RestaurantId = 1, Amount = 20,
                    CurrencyCode = "AZN", PaidAt = Now.UtcDateTime, ProviderName = "test", ProviderRef = "private-deposit-reference",
                    PaymentStatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Paid) }] };
        }
        var result = await Manager(data.Orders.Object, RoleCode.Owner, sessions: data.Sessions.Object).GetByIdAsync(1, 1, default);
        Assert.Equal(7001, result.Session!.StatusId);
        Assert.Null(result.Session.ClosedAt);
        if (state == "invalid")
        {
            Assert.True(result.Bill!.RequiresReview);
            Assert.Null(result.Bill.TotalAmount);
            Assert.Null(result.Bill.RemainingAmount);
        }
        else
        {
            var expected = TableSessionBillingPolicy.Calculate(data.Session);
            Assert.Equal(new WorkspaceOrderBillResponse(expected.TotalAmount, expected.DepositCreditAmount,
                expected.PaidAmount, expected.RemainingAmount, expected.HasPendingPayment, expected.RequiresReview), result.Bill);
            if (state == "deposit")
            {
                Assert.Equal(12m, result.Bill!.DepositCreditAmount);
                Assert.Equal(0m, result.Bill.PaidAmount);
                Assert.Equal(0m, result.Bill.RemainingAmount);
            }
        }
        Assert.DoesNotContain("reference", JsonSerializer.Serialize(result));
        Assert.Equal(2005, data.Order.StatusId);
        Assert.Null(data.Order.ClosedAt);
    }

    [Theory]
    [InlineData("missing")] [InlineData("id")] [InlineData("restaurant")] [InlineData("table")]
    [InlineData("reservation")] [InlineData("deleted")]
    public async Task SessionMetadataCannotBeTakenFromAnUnrelatedOrDeletedSession(string mismatch)
    {
        var data = DetailSessionData();
        if (mismatch == "id") data.Session.Id = 99;
        if (mismatch == "restaurant") data.Session.RestaurantId = 2;
        if (mismatch == "table") data.Session.TableId = 22;
        if (mismatch == "reservation") data.Session.ReservationId = 90;
        if (mismatch == "deleted") data.Session.IsDeleted = true;
        if (mismatch == "missing") data.Sessions.Setup(repository => repository.GetForBillingAsync(9, false,
            It.IsAny<CancellationToken>())).ReturnsAsync((TableSession?)null);
        await Assert.ThrowsAsync<NotFoundException>(() => Manager(data.Orders.Object, RoleCode.Owner,
            sessions: data.Sessions.Object).GetByIdAsync(1, 1, default));
    }

    [Fact]
    public async Task RevocationAfterBillingReadDiscardsSessionAndFinancialMetadata()
    {
        var data = DetailSessionData();
        data.Orders.SetupSequence(repository => repository.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Asia/Baku").ReturnsAsync((string?)null);
        await Assert.ThrowsAsync<ForbiddenException>(() => Manager(data.Orders.Object, RoleCode.Owner,
            sessions: data.Sessions.Object).GetByIdAsync(1, 1, default));
        Assert.Equal(7001, data.Session.StatusId);
        Assert.Empty(data.Session.Payments);
    }

    [Fact]
    public async Task SeatedReservationCustomerAndWaiterOrdersBothAppearInTheWorkspaceWithoutPreorders()
    {
        await using var db = await DatabaseAsync();
        db.Reservations.Add(new Reservation { Id = 90, RestaurantId = 1, TableId = 11, CustomerUserId = 102,
            StatusId = StatusIds.Reservation(ReservationStatus.Seated), ReservedAt = Now.UtcDateTime });
        db.TableSessions.Add(new TableSession { Id = 9, RestaurantId = 1, TableId = 11, ReservationId = 90,
            CustomerUserId = 102, StatusId = StatusIds.TableSession(TableSessionStatus.Open), OpenedAt = Now.UtcDateTime });
        var orders = await db.Orders.Where(order => order.Id == 1 || order.Id == 2).ToListAsync();
        foreach (var order in orders) { order.ReservationId = 90; order.TableSessionId = 9; }
        orders.Single(order => order.Id == 1).SourceId = 1;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new WorkspaceOrderRepository(db);
        var page = await repo.GetPageAsync(new(102, RoleCode.Owner, 1), Filter(), default);
        Assert.Equal(2, page.TotalCount);
        Assert.All(page.Items, order => { Assert.Equal(90, order.ReservationId); Assert.Equal(9, order.TableSessionId); });
        Assert.Equal(new[] { 1, 2 }, page.Items.Select(order => order.SourceId).Order());
        var detail = await Manager(repo, RoleCode.Owner, sessions: new TableSessionRepository(db)).GetByIdAsync(1, 1, default);
        Assert.Equal(9, detail.Session!.Id);
        Assert.Equal(7001, detail.Session.StatusId);
        Assert.Null(detail.Session.ClosedAt);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Empty(await db.Payments.ToListAsync());
        Assert.Empty(await db.InventoryMovements.ToListAsync());
    }

    /// <summary>Sifaris ile sessiya veziyyetini ayri sinamaq ucun yalniz yaddaşda hazir ve odenilmemis masa hesabi qurur.</summary>
    private static (Order Order, TableSession Session, Mock<IWorkspaceOrderRepository> Orders, Mock<ITableSessionRepository> Sessions) DetailSessionData()
    {
        var order = new Order { Id = 1, RestaurantId = 1, TableId = 11, TableSessionId = 9, StatusId = 2005,
            SourceId = 2, OpenedAt = Now.UtcDateTime.AddMinutes(-30), Table = new Table { Id = 11, TableNo = 1 },
            ServedAt = Now.UtcDateTime, OrderItems = [new OrderItem { Id = 1, NameSnapshot = "Latte",
                Quantity = 1, UnitPriceSnapshot = 12, LineTotal = 12 }] };
        var session = new TableSession { Id = 9, RestaurantId = 1, TableId = 11, StatusId = 7001,
            OpenedAt = Now.UtcDateTime.AddHours(-1), Orders = [order] };
        var orders = new Mock<IWorkspaceOrderRepository>();
        orders.Setup(repository => repository.GetTimeZoneAsync(It.IsAny<WorkspaceOrderScope>(), It.IsAny<CancellationToken>())).ReturnsAsync("Asia/Baku");
        orders.Setup(repository => repository.GetByIdAsync(It.IsAny<WorkspaceOrderScope>(), 1, It.IsAny<CancellationToken>())).ReturnsAsync(order);
        var sessions = new Mock<ITableSessionRepository>();
        sessions.Setup(repository => repository.GetForBillingAsync(9, false, It.IsAny<CancellationToken>())).ReturnsAsync(session);
        return (order, session, orders, sessions);
    }

    /// <summary>Saxta HTTP kontekstinde aktiv restoran ve rol claim-lerini qurur; xarici servis cagrisi yaratmir.</summary>
    private static WorkspaceOrderManager Manager(IWorkspaceOrderRepository repository, RoleCode role, int user = 102,
        ITableSessionRepository? sessions = null, string language = "az")
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", user.ToString()), new Claim(ClaimTypes.Role, ((int)role).ToString()),
            new Claim("restaurantIds", "1,2"), new Claim("restaurantId", "1")], "test")) };
        http.Request.Headers["X-Active-Restaurant-Id"] = "1";
        http.Items[TextLocalizer.ContextKey] = new TranslationBootstrap().Snapshot.ForLanguage(language);
        var clock = new Mock<TimeProvider>(); clock.Setup(provider => provider.GetUtcNow()).Returns(Now);
        return new(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), Mock.Of<IMapper>(),
            new ConfigurationBuilder().Build(), repository, sessions ?? Mock.Of<ITableSessionRepository>(), clock.Object,
            new TextLocalizer(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), new TranslationBootstrap()));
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
