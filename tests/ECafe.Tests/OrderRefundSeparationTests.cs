using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class OrderRefundSeparationTests
{
    [Fact]
    public void RequestFingerprintPreservesExistingCanonicalFormatAndSortsItems()
    {
        var request = Request() with { Items = [new(12, 2), new(11, 1)] };
        var fingerprint = OrderRefundFingerprint.ForRequest(1, 2, 3, request);
        Assert.Equal("648B3916C0140C78B96D6736FE4016CCD47C6A9D0977C6623FDDA664BA994502", fingerprint);
        Assert.Equal(fingerprint, OrderRefundFingerprint.ForRequest(1, 2, 3, request with { Items = [new(11, 1), new(12, 2)] }));
        Assert.NotEqual(fingerprint, OrderRefundFingerprint.ForRequest(1, 2, 4, request));
        Assert.NotEqual(fingerprint, OrderRefundFingerprint.ForRequest(1, 2, 3, request with { ManagerNote = "Changed" }));
        Assert.NotEqual(fingerprint, OrderRefundFingerprint.ForRequest(2, 2, 3, request));
    }

    [Fact]
    public void QuoteFingerprintPreservesExistingFormatAndDetectsLedgerRevision()
    {
        var payment = new Payment { Id = 10, Amount = 40, CurrencyCode = "AZN", OrderLineSnapshotJson = "[]" };
        var ledger = new[] { new OrderRefund { Id = 5, SourcePaymentId = 10, State = OrderRefundState.Pending, Amount = 12 } };
        OrderRefundQuoteLine[] items = [new(11, "Meal", 1, 12)];
        var fingerprint = OrderRefundFingerprint.ForQuote(1, 2, payment, ledger, items);
        Assert.Equal("7221816D3F768B87C13E8C2CCA2B249A12C20CA043E1DE41AEBD247A5AB7960D", fingerprint);
        Assert.Equal(fingerprint, OrderRefundFingerprint.ForQuote(1, 2, payment,
            [new() { Id = 7, SourcePaymentId = 99, State = OrderRefundState.Failed, Amount = 4 }, .. ledger], items));
        ledger[0].State = OrderRefundState.Succeeded;
        Assert.NotEqual(fingerprint, OrderRefundFingerprint.ForQuote(1, 2, payment, ledger, items));
    }

    [Fact]
    public void NormalizationPreservesTheReviewedBodyAndCanonicalizesAuditText()
    {
        var original = Request() with { Reason = "  Issue  ", ManagerNote = "  Checked  " };
        var normalized = OrderRefundRequestPolicy.Normalize(original);
        Assert.Equal(original with { Reason = "Issue", ManagerNote = "Checked" }, normalized);
        Assert.Equal("  Issue  ", original.Reason);
    }

    [Theory]
    [InlineData("uuid")]
    [InlineData("payment")]
    [InlineData("cents")]
    [InlineData("fingerprint")]
    [InlineData("reason")]
    [InlineData("note")]
    [InlineData("duplicate")]
    [InlineData("quantity")]
    public void InvalidRequestsStillFailBeforeAnyDatabaseOrGatewayCall(string field)
    {
        var request = field switch
        {
            "uuid" => Request() with { RequestId = Guid.Empty },
            "payment" => Request() with { SourcePaymentId = 0 },
            "cents" => Request() with { ExpectedAmount = 12.001m },
            "fingerprint" => Request() with { QuoteFingerprint = new string('z', 64) },
            "reason" => Request() with { Reason = "  x " },
            "note" => Request() with { ManagerNote = new string('a', 501) },
            "duplicate" => Request() with { Items = [new(11, 1), new(11, 1)] },
            _ => Request() with { Items = [new(11, 0)] }
        };
        Assert.Throws<BadRequestException>(() => OrderRefundRequestPolicy.Normalize(request));
    }

    [Theory]
    [InlineData(OrderRefundState.Pending, "pendingRefund", 0, 12, 0)]
    [InlineData(OrderRefundState.Unknown, "pendingRefund", 0, 12, 0)]
    [InlineData(OrderRefundState.Succeeded, "noRefundableItems", 12, 0, 0)]
    [InlineData(OrderRefundState.Failed, null, 0, 0, 1)]
    public void EligibilityUsesLedgerAndPaidLinesIndependentlyOfApiProjection(OrderRefundState state,
        string? blockedCode, decimal completed, decimal reserved, int quantity)
    {
        var payment = new Payment { Id = 10, RestaurantId = 1, TableSessionId = 1, Amount = 40,
            CurrencyCode = "AZN", IsTest = true, ProviderName = "simulation", ProviderRef = "synthetic",
            PaymentMethodId = 4003, OrderLineSnapshotJson = """
            [{"orderId":2,"orderItemId":11,"name":"Meal","quantity":1,"unitAmount":12,"amount":12},
             {"orderId":3,"orderItemId":12,"name":"Other order","quantity":2,"unitAmount":14,"amount":28}]
            """ };
        var refund = new OrderRefund { RestaurantId = 1, TableSessionId = 1, OrderId = 2,
            SourcePaymentId = 10, State = state, Amount = 12, CurrencyCode = "AZN", IsTest = true,
            Lines = [new() { OrderItemId = 11, Quantity = 1, Amount = 12 }] };
        var assessment = OrderRefundEligibilityPolicy.Assess(2, payment, [refund], true, true, "simulation");
        Assert.Equal(blockedCode, assessment.BlockedCode);
        Assert.Equal(blockedCode == null, assessment.CanCreate);
        Assert.Equal(completed, assessment.Balance.Completed);
        Assert.Equal(reserved, assessment.Balance.Reserved);
        Assert.Equal(quantity, Assert.Single(assessment.Lines).AvailableQuantity);
        Assert.Equal(11, assessment.Lines[0].Paid.OrderItemId);
        Assert.Equal(40, payment.Amount);
    }

    /// <summary>Refaktordan əvvəlki kanonik JSON formatını sınamaq üçün dəyişməz, sintetik refund sorğusu verir.</summary>
    private static CreateOrderRefundRequest Request()
        => new(Guid.Parse("11111111-1111-4111-8111-111111111111"), 10,
            [new(11, 1), new(12, 2)], "Issue", "Checked", 12, new string('a', 64));
}
