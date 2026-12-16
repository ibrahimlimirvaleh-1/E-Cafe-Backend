using System.Globalization;
using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.SiteAppearance;
using ECafe.Application.Repositories;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using AppearanceAudit = ECafe.Domain.Entities.AuditLog;

namespace ECafe.Application.Services.SiteAppearance;

public sealed class SiteHolidayManager(ISiteHolidaySettingRepository repository, IUserRepository users,
    IUserRefreshTokenRepository sessions, IBaseRepository<RolePermission> permissions, IBaseRepository<AppearanceAudit> audit, IApplicationDbTransactionFactory transactions,
    IHttpContextAccessor http, TimeProvider clock, SiteHolidayPublicCache cache) : ISiteHolidayService
{
    public async Task<SiteHolidayAdminResponse> GetAdminAsync(CancellationToken token)
    {
        await RequireAdminAsync(token);
        var row = await repository.Query(value => value.Id == SiteHolidayPolicy.SingletonId).SingleOrDefaultAsync(token);
        await RequireAdminAsync(token);
        return Map(row);
    }

    public async Task<SiteHolidayAdminResponse> SaveAsync(SiteHolidayWriteRequest request, CancellationToken token)
    {
        var actor = await RequireAdminAsync(token);
        if (request is null || request.ExpectedRevision < 0 || !SiteHolidayPolicy.IsValid(request.Enabled, request.PresetKey))
            throw new BadRequestException(ErrorCode.SiteHolidayInvalid);
        await using var transaction = await transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, token);
        await sessions.AcquireUserLockAsync(actor);
        await repository.AcquireWriteLockAsync(token);
        await RequireAdminAsync(token);
        var row = await repository.QueryTracked(value => value.Id == SiteHolidayPolicy.SingletonId).SingleOrDefaultAsync(token);
        if ((row?.Revision ?? 0) != request.ExpectedRevision)
            throw new BusinessRuleException(ErrorCode.SiteHolidayChanged);
        if (row?.Enabled == request.Enabled && row.PresetKey == request.PresetKey)
        {
            await transaction.CommitAsync(token);
            cache.StoreValidated(Value(row));
            return Map(row);
        }
        if (row?.Revision == int.MaxValue) throw new BadRequestException(ErrorCode.SiteHolidayInvalid);
        if (row is null)
        {
            row = new SiteHolidaySetting { Id = SiteHolidayPolicy.SingletonId };
            await repository.Add(row);
        }
        row.Enabled = request.Enabled;
        row.PresetKey = request.PresetKey;
        row.Revision++;
        row.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        row.UpdatedByUserId = actor;
        await audit.Add(new AppearanceAudit
        {
            UserId = actor, ActorRoleId = (int)RoleCode.SuperAdmin, EntityName = AuditEntityTypes.SiteHolidaySetting, EntityId = row.Id,
            Action = AuditActions.SiteHolidaySettingChanged, OccurredAt = row.UpdatedAt,
            Metadata = System.Text.Json.JsonSerializer.Serialize(new { row.Enabled, row.PresetKey, row.Revision })
        });
        try { await repository.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.SiteHolidayChanged); }
        await transaction.CommitAsync(token);
        cache.StoreValidated(Value(row));
        return Map(row);
    }

    public Task<SiteHolidayPublicResponse> GetPublicAsync(CancellationToken token) => cache.GetAsync(ReadPublicValueAsync, token);

    /// <summary>Canlı hesab, qlobal rol, seçilmiş profil, cihaz sessiyası və cari görünüş permission-unu yoxlayır; kilid gözləməsindən sonra da yenidən çağırılır.</summary>
    private async Task<int> RequireAdminAsync(CancellationToken token)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var id) || id <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var globalRole) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device ||
            !await users.Query(row => row.Id == id && row.IsActive && row.SessionVersion == version && row.RoleId == globalRole).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(id, device, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var selected = http.HttpContext!.Request.Headers[RequestHeaderNames.ActiveRoleId].ToString();
        if (globalRole != (int)RoleCode.SuperAdmin || selected.Length > 0 && selected != ((int)RoleCode.SuperAdmin).ToString(CultureInfo.InvariantCulture))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        if (!await permissions.Query(row => row.RoleId == (int)RoleCode.SuperAdmin &&
            row.PermissionId == (int)PermissionCode.ManageSiteAppearance && !row.Permission.IsDeleted).AnyAsync(token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return id;
    }

    /// <summary>Public üçün yalnız effektiv ayarı oxuyur; pozulmuş saxlanmış məlumat script və ya naməlum preset kimi yayılmır.</summary>
    private async Task<SiteHolidayValue> ReadPublicValueAsync(CancellationToken token)
    {
        var row = await repository.Query(value => value.Id == SiteHolidayPolicy.SingletonId).SingleOrDefaultAsync(token);
        if (row is not null && (row.Revision <= 0 || !SiteHolidayPolicy.IsValid(row.Enabled, row.PresetKey)))
            throw new InvalidDataException("Invalid site holiday configuration.");
        return row is null ? SiteHolidayValue.Default : Value(row);
    }

    /// <summary>Audit müəllifini və saxlanmış bağlı seçimə aid daxili məlumatları public keşə daşımır.</summary>
    private static SiteHolidayValue Value(SiteHolidaySetting row) => new(row.Enabled, row.Enabled ? row.PresetKey : null, row.Revision);

    /// <summary>Adminə həqiqi saxlanmış seçim və revision verir; boş bazada heç nə yazmadan bağlı default qaytarır.</summary>
    private static SiteHolidayAdminResponse Map(SiteHolidaySetting? row)
        => new(row?.Enabled ?? false, row?.PresetKey, row?.Revision ?? 0,
            row is null ? null : new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAt, DateTimeKind.Utc)), SiteHolidayPolicy.PresetKeys);
}
