using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundByRequestQueryHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundByRequestQuery, OrderRefundOperationResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundOperationResponse> Handle(
        OrderRefundByRequestQuery request,
        CancellationToken token)
        => service.GetByRequestAsync(
            request.RestaurantId,
            request.OrderId,
            request.RequestId,
            token);
}
