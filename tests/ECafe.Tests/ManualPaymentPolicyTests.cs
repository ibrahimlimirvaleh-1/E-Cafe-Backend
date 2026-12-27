using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class ManualPaymentPolicyTests
{
    [Theory]
    [InlineData("0", "0.00")]
    [InlineData("11", "11.00")]
    [InlineData("3.7", "3.70")]
    [InlineData("99999999.99", "99999999.99")]
    public void ExactMoneyDoesNotRound(string input, string expected)
        => Assert.Equal(expected, ManualPaymentPolicy.Format(ManualPaymentPolicy.ParseAmount(input)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" 1")]
    [InlineData("-1")]
    [InlineData("1.001")]
    [InlineData("1e1")]
    [InlineData("1,2")]
    [InlineData("100000000")]
    [InlineData("1.00000000000000000000000000001")]
    public void InvalidMoneyCannotBecomeRoundedPayment(string? input)
        => Assert.Throws<BusinessRuleException>(() => ManualPaymentPolicy.ParseAmount(input));

    [Fact]
    public void PartialCashKeepsDebtAndExcessNotesAreNotReceipt()
    {
        var bill = new TableSessionBill(100, 0, 0, 100, false, false, false, false, true, "bill");
        ManualPaymentPolicy.Validate(bill, "bill", 100, 30, 0, 50, true, false);
        Assert.Equal(70, bill.RemainingAmount - 30);
        Assert.Equal(20, 50 - 30);
        Assert.Throws<BusinessRuleException>(() => ManualPaymentPolicy.Validate(bill, "bill", 100, 30, 70, 50, true, false));
    }

    [Fact]
    public void OldBalanceAndPendingOrUnservedBillCannotRecord()
    {
        var bill = new TableSessionBill(100, 0, 30, 70, false, false, false, false, true, "bill");
        Assert.Equal(ErrorCode.ManualPaymentChanged, Assert.Throws<BusinessRuleException>(() =>
            ManualPaymentPolicy.Validate(bill, "bill", 100, 30, 0, 30, true, false)).Code);
        foreach (var blocked in new[] { bill with { HasUnservedOrders = true }, bill with { HasBlockingSettlementPayment = true },
            bill with { IsOpen = false }, bill with { RequiresReview = true } })
            Assert.Throws<BusinessRuleException>(() => ManualPaymentPolicy.Validate(blocked, "bill", 70, 30, 0, 30, true, false));
    }

    [Fact]
    public void ManualCashAndCardAreNotProviderConfirmation()
    {
        var payment = new Payment { IsManual = true, ManualRequestId = Guid.NewGuid(), CreatedByUserId = 2, TableSessionId = 1,
            PaymentMethodId = ManualPaymentPolicy.CashMethodId, Amount = 11, CashReceivedAmount = 50, PaidAt = DateTime.UtcNow,
            PaymentStatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Paid) };
        Assert.True(ManualPaymentPolicy.IsRecorded(payment));
        payment.ProviderName = "simulation";
        Assert.False(ManualPaymentPolicy.IsRecorded(payment));
        payment.ProviderName = null;
        payment.CashReceivedAmount = 10;
        Assert.False(ManualPaymentPolicy.IsRecorded(payment));
        payment.PaymentMethodId = ManualPaymentPolicy.CardMethodId;
        payment.CashReceivedAmount = null;
        Assert.True(ManualPaymentPolicy.IsRecorded(payment));
    }

    [Fact]
    public void BillMaximumAlreadyBoundsPartialPaymentExpectedBalance()
    {
        var session = new TableSession { Id = 1, RestaurantId = 1, TableId = 1,
            StatusId = StatusIds.TableSession(TableSessionStatus.Open),
            Orders = [new Order { Id = 1, RestaurantId = 1, TableSessionId = 1, TableId = 1, ServedAt = DateTime.UtcNow,
                StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served),
                OrderItems = [new OrderItem { Quantity = 1, UnitPriceSnapshot = 100000000m, LineTotal = 100000000m }] }] };
        Assert.Equal(ErrorCode.SessionBillInvalid, Assert.Throws<BusinessRuleException>(() => TableSessionBillingPolicy.Calculate(session)).Code);
    }
}
