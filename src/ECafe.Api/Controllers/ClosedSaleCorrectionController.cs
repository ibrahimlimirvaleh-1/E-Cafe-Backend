using ECafe.Api.Security;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Routes;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.Manager)]
[HasPermission(PermissionCode.ManagePayments)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ClosedSaleCorrectionController(IClosedSaleCorrectionService service) : BaseController
{
    /// <summary>Menecerin icazəli bağlanmış sifarişinin düzəldilə bilən sətirlərini oxuyur.</summary>
    [HttpGet(ClosedSaleCorrectionRoutes.Context)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    public async Task<IActionResult> Context(int restaurantId, int orderId, CancellationToken token)
        => Ok(await service.GetContextAsync(restaurantId, orderId, token));

    /// <summary>Eyni UUID üçün ayrıca uçot fərqini bir dəfə saxlayır; geri ödəniş başlatmır.</summary>
    [HttpPost(ClosedSaleCorrectionRoutes.Context)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentMutation)]
    public async Task<IActionResult> Record(int restaurantId, int orderId, [FromBody] ClosedSaleCorrectionRequest body, CancellationToken token)
        => Ok(await service.RecordAsync(restaurantId, orderId, body, token));

    /// <summary>Naməlum nəticədən sonra yeni qeyd yaratmadan əvvəlki düzəlişi oxuyur.</summary>
    [HttpGet(ClosedSaleCorrectionRoutes.ByRequest)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    public async Task<IActionResult> ByRequest(int restaurantId, int orderId, Guid requestId, CancellationToken token)
        => Ok(await service.GetByRequestAsync(restaurantId, orderId, requestId, token));
}
