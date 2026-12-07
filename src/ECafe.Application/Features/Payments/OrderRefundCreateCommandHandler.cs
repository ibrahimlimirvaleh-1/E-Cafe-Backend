using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundCreateCommandHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundCreateCommand, OrderRefundOperationResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundOperationResponse> Handle(
        OrderRefundCreateCommand request,
        CancellationToken token)
        => service.CreateAsync(
            request.RestaurantId,
            request.OrderId,
            request.Body,
            token);
}
