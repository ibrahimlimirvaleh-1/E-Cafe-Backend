using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed class CampaignEmailPreferences(ECafeDbContext context, IHttpContextAccessor http, IDataProtectionProvider protection, TimeProvider clock)
{
    public async Task<CampaignEmailPreferenceResponse> GetAsync(CancellationToken token)
    {
        var userId = await RequireCustomerAsync(token);
        var result = await context.CampaignEmailPreferences.AsNoTracking().Where(row => row.UserId == userId)
            .Select(row => new CampaignEmailPreferenceResponse(row.EmailEnabled, row.Version)).SingleOrDefaultAsync(token) ?? new(true, 0);
        await RequireCustomerAsync(token);
        return result;
    }

    public async Task<CampaignEmailPreferenceResponse> SetAsync(CampaignEmailPreferenceRequest request, CancellationToken token)
    {
        if (request is null || request.EmailEnabled is null || request.ExpectedVersion is null or < 0) throw Invalid();
        var userId = await RequireCustomerAsync(token);
        await using var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null;
        await LockAsync(userId, token);
        await RequireCustomerAsync(token);
        var row = await context.CampaignEmailPreferences.SingleOrDefaultAsync(row => row.UserId == userId, token);
        if ((row?.Version ?? 0) != request.ExpectedVersion || row?.Version == int.MaxValue)
            throw new BusinessRuleException(ErrorCode.CampaignChanged);
        row ??= Add(userId);
        row.EmailEnabled = request.EmailEnabled.Value;
        row.Version++;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await context.SaveChangesAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
        return new(row.EmailEnabled, row.Version);
    }

    public async Task UnsubscribeAsync(string? value, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048) throw Invalid();
        int userId;
        try
        {
            if (!int.TryParse(Protector().Unprotect(value), NumberStyles.None, CultureInfo.InvariantCulture, out userId) || userId <= 0) throw Invalid();
        }
        catch (CryptographicException) { throw Invalid(); }
        await using var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null;
        await LockAsync(userId, token);
        if (await context.Users.AnyAsync(row => row.Id == userId, token))
        {
            var row = await context.CampaignEmailPreferences.SingleOrDefaultAsync(row => row.UserId == userId, token) ?? Add(userId);
            if (row.EmailEnabled)
            {
                row.EmailEnabled = false;
                if (row.Version < int.MaxValue) row.Version++;
                row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await context.SaveChangesAsync(token);
            }
        }
        if (transaction is not null) await transaction.CommitAsync(token);
    }

    /// <summary>Məktubun yalnız imtina əməliyyatına yararlı opaque tokenini yaradır; token hesab oxumağa və yenidən aktivləşdirməyə icazə vermir.</summary>
    public string CreateUnsubscribeToken(int userId) => Protector().Protect(userId.ToString(CultureInfo.InvariantCulture));

    /// <summary>Həqiqi şəxsi müştəri hesabını və canlı cihaz sessiyasını yoxlayır; işçi profilindən marketing ayarı dəyişdirilmir.</summary>
    private async Task<int> RequireCustomerAsync(CancellationToken token)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var id) || id <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } session ||
            !await context.Users.AnyAsync(row => row.Id == id && row.IsActive && row.SessionVersion == version, token) ||
            !await context.UserRefreshTokens.AnyAsync(row => row.UserId == id && row.SessionId == session && row.RevokedAt == null &&
                row.ExpiresAt > clock.GetUtcNow().UtcDateTime, token))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var selectedRole = http.HttpContext!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
        if (principal.FindFirstValue(ClaimTypes.Role) != ((int)RoleCode.Customer).ToString(CultureInfo.InvariantCulture) ||
            selectedRole.Length > 0 && selectedRole != ((int)RoleCode.Customer).ToString(CultureInfo.InvariantCulture) ||
            !await context.Users.AnyAsync(row => row.Id == id && row.RoleId == (int)RoleCode.Customer, token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return id;
    }

    /// <summary>Yalnız eyni istifadəçinin marketing ayar yazılarını ardıcıllaşdırır; xarici göndəriş zamanı DB kilidi saxlamır.</summary>
    private Task LockAsync(int userId, CancellationToken token)
        => context.Database.IsNpgsql() ? context.TransactionLocks.LockUserAsync(userId, token) : Task.CompletedTask;

    /// <summary>İlk açıq seçim üçün sıfır bazalı versiya yaradır; sadəcə GET bazaya yazmır.</summary>
    private CampaignEmailPreference Add(int userId)
    {
        var row = new CampaignEmailPreference { UserId = userId, Version = 0, EmailEnabled = true };
        context.CampaignEmailPreferences.Add(row);
        return row;
    }

    /// <summary>Başqa password, MFA və sessiya tokenlərindən ayrı DataProtection məqsədi istifadə edir.</summary>
    private IDataProtector Protector() => protection.CreateProtector("ECafe.CampaignEmail.Unsubscribe.v1");

    /// <summary>Etibarsız token və payload üçün hesab haqqında məlumat verməyən sabit xətanı qaytarır.</summary>
    private static BadRequestException Invalid() => new(ErrorCode.CampaignInvalid);
}
