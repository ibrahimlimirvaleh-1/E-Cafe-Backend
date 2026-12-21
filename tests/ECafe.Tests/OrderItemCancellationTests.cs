using System.Reflection;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Mappings;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace ECafe.Tests;

public sealed class OrderItemCancellationTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(" \t\r\n ", "")]
    [InlineData("  Guest changed mind  ", "Guest changed mind")]
    public void OptionalItemReasonNormalizesWithoutWeakeningTheFullCancellationReason(string? input, string expected)
    {
        Assert.Equal(expected, OrderItemCancellationPolicy.NormalizeReason(input));
        if (expected.Length == 0)
            Assert.Equal(ErrorCode.OrderCancellationReasonInvalid,
                Assert.Throws<BusinessRuleException>(() => OrderCancellationPolicy.NormalizeReason(input)).Code);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("ab")]
    public void ProvidedItemReasonRetainsExistingMinimumLength(string reason)
        => Assert.Equal(ErrorCode.OrderCancellationReasonInvalid,
            Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.NormalizeReason(reason)).Code);

    [Fact]
    public void OptionalItemReasonRetainsExistingMaximumLength()
    {
        Assert.Equal(500, OrderItemCancellationPolicy.NormalizeReason(new string('x', 500)).Length);
        Assert.Equal(ErrorCode.OrderCancellationReasonInvalid,
            Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.NormalizeReason(new string('x', 501))).Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreparingItemRequestAllowsEmptyReasonButFullRequestAndKitchenDecisionStillRequireOne(bool customer)
    {
        var order = Sample();
        var now = DateTime.UtcNow;
        order.StatusId = 2003;
        order.SentToKitchenAt = order.AcceptedAt = order.PreparingAt = now;
        Assert.Throws<BusinessRuleException>(() => OrderCancellationRequestPolicy.Request(order, customer, 7, now, null));
        Assert.Null(order.CancellationRequest);
        Assert.Equal(ErrorCode.OrderItemCancellationInvalid, Assert.Throws<BusinessRuleException>(() =>
            OrderCancellationRequestPolicy.Request(order, customer, 7, now, null, [])).Code);
        var selection = OrderItemCancellationPolicy.Select(order, [new(1, 1)]);
        Assert.True(OrderCancellationRequestPolicy.Request(order, customer, 7, now, null, selection));
        Assert.Equal("", order.CancellationRequest!.Reason);
        Assert.Single(OrderItemCancellationPolicy.Read(order.CancellationRequest.SelectedItemsJson)!);
        Assert.All(order.OrderItems, line => Assert.Equal(0, line.CancelledQuantity));
        if (customer) Assert.True(OrderCancellationRequestPolicy.Forward(order, 7, now));
        Assert.Throws<BusinessRuleException>(() => OrderCancellationRequestPolicy.Decide(order, true, 8, now, ""));
        Assert.Null(order.CancellationRequest.ResolvedAt);
        Assert.True(OrderCancellationRequestPolicy.Decide(order, true, 8, now, "Kitchen confirmed"));
        Assert.Equal(1, order.OrderItems.First().CancelledQuantity);
    }

    [Fact]
    public void OneLatteCanBeCancelledWithoutCancellingAmericanoOrTheOriginalSnapshot()
    {
        var order = Sample();
        var before = TableSessionBillingPolicy.Calculate(order.TableSession!);
        var selection = OrderItemCancellationPolicy.Select(order, [new(1, 1)]);
        OrderItemCancellationPolicy.Apply(order, selection, 7, DateTime.UtcNow, "Guest changed mind");
        Assert.Equal(2, order.OrderItems.First().Quantity);
        Assert.Equal(1, order.OrderItems.First().CancelledQuantity);
        Assert.Equal(5m, order.OrderItems.First().LineTotal);
        Assert.Equal(3m, order.OrderItems.Last().LineTotal);
        Assert.Equal(2001, order.StatusId);
        Assert.Null(order.CancelledAt);
        var after = TableSessionBillingPolicy.Calculate(order.TableSession!);
        Assert.Equal(13m, before.TotalAmount);
        Assert.Equal(8m, after.TotalAmount);
        Assert.NotEqual(before.Fingerprint, after.Fingerprint);
        Assert.Equal(8m, OrderResponseMapper.Map(order).Subtotal);
        Assert.Equal(1, OrderResponseMapper.Map(order).Items.First().CancelledQuantity);
        Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.Apply(order, selection, 7, DateTime.UtcNow, "Replay"));
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(3)]
    public void InvalidQuantitiesDoNotChangeTheOrder(int quantity)
    {
        var order = Sample();
        Assert.Equal(ErrorCode.OrderItemCancellationInvalid, Assert.Throws<BusinessRuleException>(() =>
            OrderItemCancellationPolicy.Select(order, [new(1, quantity)])).Code);
        Assert.Equal(0, order.OrderItems.First().CancelledQuantity);
        Assert.Equal(10m, order.OrderItems.First().LineTotal);
    }

    [Fact]
    public void DuplicateForeignAndAlreadyCancelledLinesAreRejected()
    {
        var order = Sample();
        Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.Select(order, [new(1, 1), new(1, 1)]));
        Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.Select(order, [new(999, 1)]));
        Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.Select(order, []));
        var selection = OrderItemCancellationPolicy.Select(order, [new(1, 2), new(2, 1)]);
        OrderItemCancellationPolicy.Apply(order, selection, 7, DateTime.UtcNow, "All remaining");
        Assert.Equal(2007, order.StatusId);
        Assert.NotNull(order.CancelledAt);
        Assert.Equal(0m, TableSessionBillingPolicy.Calculate(order.TableSession!).TotalAmount);
        Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.Select(order, [new(1, 1)]));
        Assert.Null(order.TableSession!.ClosedAt);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void PreparingSelectionWaitsForKitchenAndOnlyApprovalChangesTheSelectedLine(bool approved)
    {
        var order = Sample();
        var now = DateTime.UtcNow;
        order.StatusId = 2003;
        order.SentToKitchenAt = now; order.AcceptedAt = now; order.PreparingAt = now;
        var selection = OrderItemCancellationPolicy.Select(order, [new(1, 1)]);
        OrderCancellationRequestPolicy.Request(order, false, 7, now, "Guest changed mind");
        order.CancellationRequest!.SelectedItemsJson = OrderItemCancellationPolicy.Serialize(selection);
        Assert.Equal(13m, TableSessionBillingPolicy.Calculate(order.TableSession!).TotalAmount);
        Assert.False(KitchenOrderProgressPolicy.CanApply(order, OrderStatus.Ready));
        Assert.Single(OrderCancellationRequestMapper.Map(order.CancellationRequest)!.Items!);
        OrderCancellationRequestPolicy.Decide(order, approved, 8, now, "Kitchen decision");
        Assert.Equal(approved ? 8m : 13m, TableSessionBillingPolicy.Calculate(order.TableSession!).TotalAmount);
        Assert.Equal(approved ? 1 : 0, order.OrderItems.First().CancelledQuantity);
        Assert.Equal(2003, order.StatusId);
        Assert.Null(order.CancelledAt);
        Assert.True(KitchenOrderProgressPolicy.CanApply(order, OrderStatus.Ready));
        Assert.False(OrderCancellationRequestPolicy.CanRequest(order));
    }

    [Fact]
    public void StaleSecondSelectionCannotPartiallyMutateTheFirstLine()
    {
        var order = Sample();
        var selection = OrderItemCancellationPolicy.Select(order, [new(1, 1), new(2, 1)]).ToArray();
        selection[1] = selection[1] with { PreviousCancelledQuantity = 1 };
        Assert.Throws<BusinessRuleException>(() => OrderItemCancellationPolicy.Apply(order, selection, 7, DateTime.UtcNow, "Stale decision"));
        Assert.All(order.OrderItems, line => Assert.Equal(0, line.CancelledQuantity));
        Assert.Equal(13m, order.OrderItems.Sum(line => line.LineTotal));
    }

    [Fact]
    public void ReplayMatchesQuantityAndNotTheOrderingOfClientLines()
    {
        var json = OrderItemCancellationPolicy.Serialize(OrderItemCancellationPolicy.Select(Sample(), [new(1, 1), new(2, 1)]));
        Assert.True(OrderItemCancellationPolicy.Matches(json, [new(2, 1), new(1, 1)]));
        Assert.False(OrderItemCancellationPolicy.Matches(json, [new(2, 1), new(1, 2)]));
        Assert.False(OrderItemCancellationPolicy.Matches(json, [new(1, 1), new(1, 1)]));
    }

    [Fact]
    public void NewRoutesKeepExistingRolesPermissionsAndNoPriceOrActorInput()
    {
        Assert.Equal("5", typeof(CustomerOrderController).GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.Equal($"Permission:{(int)PermissionCode.ManageOrders}", typeof(OrderFlowController).GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        Assert.Equal(new[] { "Items", "Reason", "RequestId" }, typeof(CancelOrderItemsRequest).GetProperties().Select(row => row.Name).Order());
        Assert.Equal(new[] { "OrderItemId", "Quantity" }, typeof(OrderItemCancellationQuantity).GetProperties().Select(row => row.Name).Order());
    }

    [Theory]
    [InlineData("az")] [InlineData("en")] [InlineData("ru")]
    public void NewErrorsHaveTranslations(string language)
    {
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        Assert.False(string.IsNullOrWhiteSpace(messages["api.error.OrderItemCancellationInvalid"]));
        Assert.False(string.IsNullOrWhiteSpace(messages["api.error.OrderItemCancellationConflict"]));
        var ui = messages.Where(row => row.Key.StartsWith("ui.itemCancel.", StringComparison.Ordinal)).ToList();
        Assert.Equal(23, ui.Count);
        Assert.All(ui, row => Assert.False(string.IsNullOrWhiteSpace(row.Value)));
    }

    /// <summary>İki latte və bir americano olan açıq test sessiyasını qiymət nüsxələri ilə yaradır.</summary>
    private static Order Sample()
    {
        var session = new TableSession { Id = 1, RestaurantId = 1, TableId = 1, StatusId = 7001 };
        var order = new Order { Id = 1, RestaurantId = 1, TableSessionId = 1, TableId = 1, TableSession = session, StatusId = 2001,
            OrderItems = [new() { Id = 1, OrderId = 1, ItemId = 1, NameSnapshot = "Latte", Quantity = 2, UnitPriceSnapshot = 5, LineTotal = 10 },
                new() { Id = 2, OrderId = 1, ItemId = 2, NameSnapshot = "Americano", Quantity = 1, UnitPriceSnapshot = 3, LineTotal = 3 }] };
        session.Orders.Add(order);
        return order;
    }
}
