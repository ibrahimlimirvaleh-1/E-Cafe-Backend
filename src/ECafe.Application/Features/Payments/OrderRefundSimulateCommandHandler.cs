using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundSimulateCommandHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundSimulateCommand, OrderRefundOperationResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundOperationResponse> Handle(
        OrderRefundSimulateCommand request,
        CancellationToken token)
        => service.SimulateAsync(
            request.RestaurantId,
            request.OrderId,
            request.RefundId,
            request.Status,
            token);
}
