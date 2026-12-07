using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Payments.Abstract;



public interface IOrderRefundGateway
{
    string Name { get; }
    bool IsTest { get; }
    Task<OrderRefundGatewayResult> SubmitAsync(Payment payment, OrderRefund refund, CancellationToken token);
    Task<OrderRefundGatewayResult> VerifyAsync(Payment payment, OrderRefund refund, CancellationToken token);
}
