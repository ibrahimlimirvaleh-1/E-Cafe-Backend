using System.Reflection;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Payments;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Xunit;

namespace ECafe.Tests;

public sealed class OrderRefundTests
{
    [Theory]
    [InlineData(OrderRefundState.Pending, 0, 12, 40, 28)]
    [InlineData(OrderRefundState.Unknown, 0, 12, 40, 28)]
    [InlineData(OrderRefundState.Succeeded, 12, 0, 28, 28)]
    [InlineData(OrderRefundState.Failed, 0, 0, 40, 40)]
    public void OnlySucceededReducesNetAndUnknownStillReserves(OrderRefundState state, decimal complete, decimal reserved, decimal net, decimal available)
    {
        var payment = Payment();
        var ledger = new[] { Refund(state) };
        Assert.Equal(new OrderRefundBalance(complete, reserved, net, available), OrderRefundPolicy.Balance(payment, ledger));
        Assert.Equal(40, payment.Amount);
        Assert.Null(payment.RefundedAt);
        var line = Assert.Single(OrderRefundPolicy.Lines(payment, [new(1, 11, "Meal", 3, 12, 36)], ledger));
        Assert.Equal(state == OrderRefundState.Succeeded ? 1 : 0, line.RefundedQuantity);
        Assert.Equal(OrderRefundPolicy.IsActive(state) ? 1 : 0, line.ReservedQuantity);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[]")]
    [InlineData("{broken")]
    [InlineData("{}")]
    [InlineData("[{\"orderId\":1,\"orderItemId\":2,\"quantity\":1,\"unitAmount\":12,\"amount\":12}]")]
    public void MalformedLegacySnapshotIsUnavailableRatherThanInvented(string json)
    {
        var payment = Payment();
        payment.OrderLineSnapshotJson = json;
        Assert.Null(OrderPaymentSnapshotPolicy.Read(payment));
    }

    [Fact]
    public void SnapshotCapturesNetOrderPriceAndUncancelledQuantityNotCurrentMenuPrice()
    {
        var session = new TableSession { Orders = [new Order { Id = 1, StatusId = 2006, OrderItems =
            [new OrderItem { Id = 2, Quantity = 3, CancelledQuantity = 1, NameSnapshot = "Discounted", UnitPrice = 23, UnitPriceSnapshot = 20, LineTotal = 40 }] }] };
        var bill = new TableSessionBill(40, 0, 0, 40, false, false, false, true, "test");
        var payment = Payment();
        payment.OrderLineSnapshotJson = OrderPaymentSnapshotPolicy.Capture(session, bill);
        var line = Assert.Single(OrderPaymentSnapshotPolicy.Read(payment)!);
        Assert.Equal(20, line.UnitAmount);
        Assert.Equal(2, line.Quantity);
        Assert.Equal(40, line.Amount);
        Assert.Null(OrderPaymentSnapshotPolicy.Capture(session, bill with { DepositCreditAmount = 10 }));
        Assert.Null(OrderPaymentSnapshotPolicy.Capture(session, bill with { PaidAmount = 10 }));
    }

    [Fact]
    public void SnapshotRejectsDuplicateLinesMismatchedTotalsAndFractionalCents()
    {
        var payment = Payment();
        foreach (var lines in new PaidOrderLine[][] {
            [new(1, 1, "A", 1, 20, 20), new(1, 1, "A", 1, 20, 20)],
            [new(1, 1, "A", 1, 39, 39)], [new(1, 1, "A", 1000, .04m, 39)],
            [new(1, 1, "A", 1000, .040m, 40), new(1, 2, "A", 1, .001m, .001m)] })
        {
            payment.OrderLineSnapshotJson = JsonSerializer.Serialize(lines);
            Assert.Null(OrderPaymentSnapshotPolicy.Read(payment));
        }
    }

    [Fact]
    public void AccountingRejectsCrossTenantAndOverRefundedLedger()
    {
        var payment = Payment();
        var row = Refund(OrderRefundState.Succeeded);
        row.RestaurantId = 2;
        Assert.Throws<BusinessRuleException>(() => OrderRefundPolicy.Balance(payment, [row]));
        row.RestaurantId = 1;
        row.Amount = 41;
        Assert.Throws<BusinessRuleException>(() => OrderRefundPolicy.Balance(payment, [row]));
        row.Amount = 12;
        row.Lines.Single().Quantity = 4;
        Assert.Throws<BusinessRuleException>(() => OrderRefundPolicy.Lines(payment, [new(1, 11, "Meal", 3, 12, 36)], [row]));
    }

    [Fact]
    public void EndpointsRequireActualManagerAndManagePaymentsAndHaveNoStoreAndRateLimits()
    {
        var type = typeof(OrderRefundController);
        Assert.Contains(type.GetCustomAttributes<AuthorizeAttribute>(), attribute => attribute.Roles == "3");
        Assert.Equal($"Permission:{(int)PermissionCode.ManagePayments}", type.GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        Assert.True(type.GetCustomAttribute<ResponseCacheAttribute>()!.NoStore);
        Assert.NotNull(type.GetCustomAttribute<EnableRateLimitingAttribute>());
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.Equal(7, methods.Length);
        Assert.All(methods.Where(method => method.GetCustomAttribute<HttpGetAttribute>() != null),
            method => Assert.NotNull(method.GetCustomAttribute<EnableRateLimitingAttribute>()));
        Assert.NotNull(type.GetMethod("Refresh")!.GetCustomAttribute<EnableRateLimitingAttribute>());
    }

    [Fact]
    public void ErrorsAreDistinctAndBundledInAzEnRu()
    {
        var entries = new TranslationBootstrap().Snapshot.Entries;
        var codes = Enum.GetValues<ErrorCode>().Where(code => code.ToString().StartsWith("OrderRefund", StringComparison.Ordinal)).ToList();
        Assert.Equal(7, codes.Count);
        foreach (var code in codes)
        {
            var text = entries["api.error." + code];
            Assert.False(string.IsNullOrWhiteSpace(text.Az));
            Assert.False(string.IsNullOrWhiteSpace(text.En));
            Assert.False(string.IsNullOrWhiteSpace(text.Ru));
            Assert.NotEqual(text.Az, text.En);
        }
        var ui = entries.Where(pair => pair.Key.StartsWith("ui.managerRefund.", StringComparison.Ordinal)).ToList();
        Assert.Equal(88, ui.Count);
        Assert.All(ui, pair =>
        {
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Az));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.En));
            Assert.False(string.IsNullOrWhiteSpace(pair.Value.Ru));
        });
    }

    /// <summary>Ilkin maliyye meblegini policy ucun sadelesdirilmis deyismez fixture kimi verir.</summary>
    private static Payment Payment() => new() { Id = 10, RestaurantId = 1, TableSessionId = 1, Amount = 40, CurrencyCode = "AZN", IsTest = true };

    /// <summary>Yalniz ayri refund ledgerini qurur; sifarisin cancelledQuantity/stokuna toxunmur.</summary>
    private static OrderRefund Refund(OrderRefundState state) => new() { SourcePaymentId = 10, RestaurantId = 1,
        OrderId = 1, TableSessionId = 1, State = state, Amount = 12, CurrencyCode = "AZN", IsTest = true,
        Lines = [new() { OrderItemId = 11, Quantity = 1, Amount = 12 }] };
}
