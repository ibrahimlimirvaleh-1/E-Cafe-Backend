using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed class OrderRefundQuoteCommandHandler(IOrderRefundService service)
    : IRequestHandler<OrderRefundQuoteCommand, OrderRefundQuoteResponse>
{
    /// <summary>Yalnız bu sorğunu refund servisinə ötürür; aidiyyət və maliyyə qaydaları servisdə saxlanılır.</summary>
    public Task<OrderRefundQuoteResponse> Handle(
        OrderRefundQuoteCommand request,
        CancellationToken token)
        => service.QuoteAsync(
            request.RestaurantId,
            request.OrderId,
            request.Body,
            token);
}
