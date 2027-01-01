using System.Data;
using System.Security.Claims;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed class ReservationPreselectionManager(IRestaurantRepository restaurants, IUserRepository users,
    IUserRefreshTokenRepository sessions, IBaseRepository<RolePermission> permissions,
    IApplicationDbTransactionFactory transactions, IAuditLogService audit, IHttpContextAccessor http, TimeProvider clock,
    RestaurantPackageAccess packageAccess)
    : IReservationPreselectionService
{
    public async Task<PreselectionSettingResponse> GetAsync(int restaurantId, CancellationToken token)
    {
        await RequireManagerAsync(restaurantId, token);
        var row = await AvailableRestaurants(false).SingleOrDefaultAsync(row => row.Id == restaurantId, token)
            ?? throw new ForbiddenException(ErrorCode.AccessDenied);
        var allowsOrders = await packageAccess.AllowsNewOrdersAsync(restaurantId, token);
        await RequireManagerAsync(restaurantId, token);
        return Map(row, allowsOrders);
    }

    public async Task<PreselectionSettingResponse> SetAsync(int restaurantId, SetPreselectionSettingRequest request, CancellationToken token)
    {
        var actor = await RequireManagerAsync(restaurantId, token);
        if (request is null) throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await sessions.AcquireUserLockAsync(actor);
        await restaurants.AcquireScheduleLockAsync(restaurantId, token);
        await RequireManagerAsync(restaurantId, token);
        var row = await AvailableRestaurants(true).SingleOrDefaultAsync(row => row.Id == restaurantId, token)
            ?? throw new ForbiddenException(ErrorCode.AccessDenied);
        ReservationPreselectionPolicy.EnsureCanChange(request.Enabled, request.ExpectedVersion, row.ReservationPreselectionVersion);
        if (row.ReservationPreselectionEnabled != request.Enabled)
        {
            if (row.ReservationPreselectionVersion == long.MaxValue)
                throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
            row.ReservationPreselectionEnabled = request.Enabled;
            row.ReservationPreselectionVersion++;
            try { await restaurants.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.PreselectionSettingChanged); }
            await audit.RecordRestaurantActionAsync(restaurantId, AuditActions.ReservationPreselectionSettingChanged,
                new { enabled = row.ReservationPreselectionEnabled, version = row.ReservationPreselectionVersion });
        }
        var allowsOrders = await packageAccess.AllowsNewOrdersAsync(restaurantId, token);
        await transaction.CommitAsync(token);
        return Map(row, allowsOrders);
    }

    public async Task<PublicPreselectionResponse> GetPublicAsync(int restaurantId, CancellationToken token)
    {
        if (restaurantId <= 0) throw new BadRequestException(ErrorCode.InvalidRestaurantId);
        var row = await AvailableRestaurants(false).Where(row => row.Id == restaurantId)
            .Select(row => new { row.Id, row.ReservationPreselectionEnabled }).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.RestaurantNotFound);
        var allowsOrders = await packageAccess.AllowsNewOrdersAsync(restaurantId, token);
        var reason = Reason(row.ReservationPreselectionEnabled, allowsOrders);
        var allowed = reason is null;
        return new(row.Id, allowed, ReservationPreselectionPolicy.Ready, allowed,
            ReservationPreselectionPolicy.ExistingSelectionSupported, reason);
    }

    /// <summary>Canli hesab, cihaz, versiya, secilmis filial, faktiki menecer teyinati ve icazeni JWT-den ayri yoxlayir.</summary>
    private async Task<int> RequireManagerAsync(int restaurantId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var context = http.HttpContext;
        var principal = context?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.UserId), out var userId) || userId <= 0 ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.Role), out var globalRole) ||
            principal.FindFirstValue(AuthenticationClaimTypes.SessionId) is not { Length: > 0 } device)
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        if (restaurantId <= 0 || context!.Request.Headers[RequestHeaderNames.ActiveRestaurantId] != restaurantId.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            context.Request.Headers[RequestHeaderNames.ActiveRoleId] != ((int)RoleCode.Manager).ToString(System.Globalization.CultureInfo.InvariantCulture))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        if (!await users.Query(user => user.Id == userId && user.IsActive && user.SessionVersion == version && user.RoleId == globalRole &&
                user.UserRestaurants.Any(assignment => assignment.RestaurantId == restaurantId && assignment.IsActive &&
                    assignment.RoleId == (int)RoleCode.Manager)).AnyAsync(token) ||
            !await permissions.Query(permission => permission.RoleId == (int)RoleCode.Manager &&
                permission.PermissionId == (int)PermissionCode.EditRestaurantInfo).AnyAsync(token) ||
            !await sessions.HasActiveUserSessionAsync(userId, device, clock.GetUtcNow().UtcDateTime))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return userId;
    }

    /// <summary>Ayar və ictimai imkan yeni qiymətli müqavilənin bitmə sərhədini aşmır.</summary>
    private IQueryable<Domain.Entities.Restaurant> AvailableRestaurants(bool tracked)
    {
        var status = StatusIds.Contract(ContractStatus.Active);
        var now = clock.GetUtcNow().UtcDateTime;
        return (tracked ? restaurants.QueryTracked() : restaurants.Query()).Where(row => row.IsActive &&
            row.Contracts.Any(contract => !contract.IsDeleted && contract.StatusId == status &&
                (contract.EndDate == null || contract.EndDate > now ||
                    (contract.PackageFee == null && contract.EndDate == now))));
    }

    /// <summary>Saxlanmış restoran ayarını paket və axın hazırlığından asılı olan faktiki seçim hüququndan ayırır.</summary>
    private static PreselectionSettingResponse Map(Domain.Entities.Restaurant row, bool allowsOrders)
    {
        var reason = Reason(row.ReservationPreselectionEnabled, allowsOrders);
        return new(row.Id, row.ReservationPreselectionEnabled, row.ReservationPreselectionVersion,
            ReservationPreselectionPolicy.Ready, ReservationPreselectionPolicy.Ready,
            reason is null, ReservationPreselectionPolicy.ExistingSelectionSupported, reason,
            ReservationPreselectionPolicy.Blockers);
    }

    /// <summary>Paket məhdudiyyətini restoranın bağlı ayarından və hazır olmayan axından fərqləndirir.</summary>
    private static string? Reason(bool enabled, bool allowsOrders)
        => !allowsOrders ? nameof(ErrorCode.PackageModuleUnavailable)
            : !ReservationPreselectionPolicy.Ready ? nameof(ErrorCode.PreselectionFlowNotReady)
            : !enabled ? nameof(ErrorCode.PreselectionDisabled) : null;
}
