using ECafe.Application.Repositories.Order;
using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Payments.Concrete;

internal sealed record OrderRefundScope(
    WorkspaceOrderScope Access,
    Domain.Entities.Order Order,
    TableSession? Session
);
