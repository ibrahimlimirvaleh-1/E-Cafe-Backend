using ECafe.Api.Security;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Features.Payments;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RefundRoutes = ECafe.Application.Routes.OrderRefundRoutes;

namespace ECafe.Api.Controllers;

[Authorize(Roles = "3")]
[HasPermission(PermissionCode.ManagePayments)]
[EnableRateLimiting(RateLimitPolicyNames.PaymentMutation)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrderRefundController : BaseController
{
    /// <summary>Yalniz menecere ilkin odenis, qaytarilmis ve rezerv limitleri qaytarir; stok ve borc deyismir.</summary>
    [HttpGet(RefundRoutes.Context)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    public async Task<IActionResult> Context(int restaurantId, int orderId, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundContextQuery(restaurantId, orderId), token));

    /// <summary>Secilmis mehsul sayinin faktiki odenilmis meblegini serverde hesablayir; refund baslatmir.</summary>
    [HttpPost(RefundRoutes.Quote)]
    public async Task<IActionResult> Quote(int restaurantId, int orderId, [FromBody] OrderRefundQuoteRequest body, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundQuoteCommand(restaurantId, orderId, body), token));

    /// <summary>UUID ve quote revisionu ile ilkin odenise bagli ayri test refundu yaradir; real pul hereketi yoxdur.</summary>
    [HttpPost(RefundRoutes.Context)]
    public async Task<IActionResult> Create(int restaurantId, int orderId, [FromBody] CreateOrderRefundRequest body, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundCreateCommand(restaurantId, orderId, body), token));

    /// <summary>Eyni refundun cari statusunu yalniz oxuyur.</summary>
    [HttpGet(RefundRoutes.Detail)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    public async Task<IActionResult> Detail(int restaurantId, int orderId, int refundId, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundQuery(restaurantId, orderId, refundId), token));

    /// <summary>POST cavabi itende yeni refund acmadan eyni UUID-ni berpa edir.</summary>
    [HttpGet(RefundRoutes.ByRequest)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    public async Task<IActionResult> ByRequest(int restaurantId, int orderId, Guid requestId, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundByRequestQuery(restaurantId, orderId, requestId), token));

    /// <summary>Yalniz movcud emeliyyati adapterden deqiqlesdirir; ikinci create cagirisi etmir.</summary>
    [HttpPost(RefundRoutes.Refresh)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRefresh)]
    public async Task<IActionResult> Refresh(int restaurantId, int orderId, int refundId, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundRefreshCommand(restaurantId, orderId, refundId), token));

    /// <summary>IsTest simulyasiyada pending/unknown/succeeded/failed neticesini yoxlayir; bank tesdiqi deyil.</summary>
    [HttpPost(RefundRoutes.Simulate)]
    public async Task<IActionResult> Simulate(int restaurantId, int orderId, int refundId, [FromBody] SimulateOrderRefundRequest body, CancellationToken token)
        => Ok(await Mediator.Send(new OrderRefundSimulateCommand(restaurantId, orderId, refundId, body.Status), token));
}
