using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundContextQueryHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundContextQuery, OrderRefundContextResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundContextResponse> Handle(
        OrderRefundContextQuery request,
        CancellationToken token)
        => service.GetContextAsync(
            request.RestaurantId,
            request.OrderId,
            token);
}
