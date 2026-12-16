using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using System.Net.Mime;
using ECafe.Api.Security;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Services.Auth.Abstract;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.SuperAdmin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(4096)]
public sealed class MfaController(IMfaService service) : BaseController
{
    [HttpGet(ApiRoutes.Mfa.Status)]
    public async Task<IActionResult> Status(CancellationToken cancellationToken)
        => Ok(await service.GetStatusAsync(cancellationToken));

    [HttpPost(ApiRoutes.Mfa.Enrollment)]
    [Consumes(MediaTypeNames.Application.Json)]
    [EnableRateLimiting(RateLimitPolicyNames.AuthLogin)]
    public async Task<IActionResult> BeginEnrollment([FromBody] MfaEnrollmentRequestDto request, CancellationToken cancellationToken)
        => Ok(await service.BeginEnrollmentAsync(request, cancellationToken));

    [HttpPost(ApiRoutes.Mfa.ConfirmEnrollment)]
    [Consumes(MediaTypeNames.Application.Json)]
    [EnableRateLimiting(RateLimitPolicyNames.AuthLogin)]
    public async Task<IActionResult> ConfirmEnrollment([FromBody] MfaCodeRequestDto request, CancellationToken cancellationToken)
        => Ok(await service.ConfirmEnrollmentAsync(request, cancellationToken));

    [HttpPost(ApiRoutes.Mfa.RecoveryCodes)]
    [Consumes(MediaTypeNames.Application.Json)]
    [EnableRateLimiting(RateLimitPolicyNames.AuthLogin)]
    public async Task<IActionResult> RegenerateRecoveryCodes([FromBody] MfaRecoveryCodesRequestDto request, CancellationToken cancellationToken)
        => Ok(await service.RegenerateRecoveryCodesAsync(request, cancellationToken));

    [HttpPost(ApiRoutes.Mfa.Replacement)]
    [Consumes(MediaTypeNames.Application.Json)]
    [EnableRateLimiting(RateLimitPolicyNames.AuthLogin)]
    public async Task<IActionResult> BeginReplacement([FromBody] MfaEnrollmentRequestDto request, CancellationToken cancellationToken)
        => Ok(await service.BeginReplacementAsync(request, cancellationToken));

    [HttpPost(ApiRoutes.Mfa.ConfirmReplacement)]
    [Consumes(MediaTypeNames.Application.Json)]
    [EnableRateLimiting(RateLimitPolicyNames.AuthLogin)]
    public async Task<IActionResult> ConfirmReplacement([FromBody] MfaCodeRequestDto request, CancellationToken cancellationToken)
        => Ok(await service.ConfirmReplacementAsync(request, cancellationToken));
}
