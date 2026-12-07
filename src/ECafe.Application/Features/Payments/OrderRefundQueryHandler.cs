using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundQueryHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundQuery, OrderRefundOperationResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundOperationResponse> Handle(
        OrderRefundQuery request,
        CancellationToken token)
        => service.GetAsync(
            request.RestaurantId,
            request.OrderId,
            request.RefundId,
            token);
}
