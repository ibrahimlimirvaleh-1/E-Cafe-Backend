using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundRefreshCommandHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundRefreshCommand, OrderRefundOperationResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundOperationResponse> Handle(
        OrderRefundRefreshCommand request,
        CancellationToken token)
        => service.RefreshAsync(
            request.RestaurantId,
            request.OrderId,
            request.RefundId,
            token);
}
