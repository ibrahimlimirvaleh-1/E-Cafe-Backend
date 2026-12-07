using ECafe.Application.Services.Payments.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;

namespace ECafe.Tests;

internal sealed class OrderRefundTestGateway : IOrderRefundGateway
{
    public string Name => "simulation";
    public bool IsTest => true;

    public int Submits;
    public int Verifies;
    public bool Timeout;
    public bool WrongAmount;
    /// <summary>Submit sayini ve namelum cavabi deterministik sinayir; pul hereketi yoxdur.</summary>
    public Task<OrderRefundGatewayResult> SubmitAsync(Payment payment, OrderRefund refund, CancellationToken token)
    {
        Interlocked.Increment(ref Submits);
        if (Timeout)
            throw new TimeoutException("test-only");
        return Task.FromResult(new OrderRefundGatewayResult(payment.ProviderRef!, refund.ProviderReference, WrongAmount ? refund.Amount + 1 : refund.Amount, refund.CurrencyCode, true, WrongAmount ? OrderRefundState.Succeeded : OrderRefundState.Pending));
    }

    /// <summary>Refresh yalniz eyni emeliyyati oxuyur; ikinci submit sayilmir.</summary>
    public Task<OrderRefundGatewayResult> VerifyAsync(Payment payment, OrderRefund refund, CancellationToken token)
    {
        Interlocked.Increment(ref Verifies);
        return Task.FromResult(new OrderRefundGatewayResult(payment.ProviderRef!, refund.ProviderReference, refund.Amount, refund.CurrencyCode, true, refund.State));
    }
}
