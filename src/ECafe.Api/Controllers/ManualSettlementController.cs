using ECafe.Api.Security;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Routes;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.ManagePayments)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ManualSettlementController(IManualSettlementService service) : BaseController
{
    /// <summary>Məsul ofisiant və menecer üçün fiziki ödənişin cari imkanını və saxlanmış qeydlərini oxuyur.</summary>
    [HttpGet(ManualSettlementRoutes.Root)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    [ProducesResponseType(typeof(ManualPaymentContext), StatusCodes.Status200OK)]
    public async Task<IActionResult> Context(int tableSessionId, CancellationToken token)
        => Ok(await service.ContextAsync(tableSessionId, token));

    /// <summary>Yalnız faktiki alınmış nağd/POS məbləğini qeydə alır; banka sorğu və masa bağlanışı etmir.</summary>
    [HttpPost(ManualSettlementRoutes.Root)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentMutation)]
    [ProducesResponseType(typeof(ManualPaymentReceipt), StatusCodes.Status200OK)]
    public async Task<IActionResult> Record(int tableSessionId, [FromBody] RecordManualPaymentRequest request, CancellationToken token)
        => Ok(await service.RecordAsync(tableSessionId, request, token));

    /// <summary>Yeni payment yaratmadan eyni müəllifin UUID nəticəsini bərpa edir.</summary>
    [HttpGet(ManualSettlementRoutes.ByRequest)]
    [EnableRateLimiting(RateLimitPolicyNames.PaymentRead)]
    [ProducesResponseType(typeof(ManualPaymentReceipt), StatusCodes.Status200OK)]
    public async Task<IActionResult> ByRequest(int tableSessionId, Guid requestId, CancellationToken token)
        => Ok(await service.ByRequestAsync(tableSessionId, requestId, token));
}
