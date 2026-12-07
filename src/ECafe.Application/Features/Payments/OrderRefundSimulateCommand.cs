using ECafe.Application.DTOs.Payment;
using MediatR;

namespace ECafe.Application.Features.Payments;

public sealed record OrderRefundSimulateCommand(
    int RestaurantId,
    int OrderId,
    int RefundId,
    string Status
) : IRequest<OrderRefundOperationResponse>;
