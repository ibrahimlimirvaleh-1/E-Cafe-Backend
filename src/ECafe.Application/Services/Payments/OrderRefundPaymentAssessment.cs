using ECafe.Domain.Policies;

namespace ECafe.Application.Services.Payments;

public sealed record OrderRefundPaymentAssessment(OrderRefundBalance Balance,
    IReadOnlyList<RefundableOrderLine> Lines, string? BlockedCode)
{
    public bool CanCreate => BlockedCode == null;
}

