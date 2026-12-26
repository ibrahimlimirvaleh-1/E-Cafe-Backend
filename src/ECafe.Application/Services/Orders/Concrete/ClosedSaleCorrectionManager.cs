using System.Data;
using System.Globalization;
using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Orders.Concrete;

public sealed class ClosedSaleCorrectionManager(IHttpContextAccessor http, IMapper mapper, IConfiguration config,
    IWorkspaceOrderRepository orders, ITableSessionRepository sessions, ITableRepository tables, IUserRepository users,
    IUserRefreshTokenRepository authSessions, IBaseRepository<RolePermission> permissions,
    IBaseRepository<ClosedSaleCorrection> corrections, IApplicationDbTransactionFactory transactions,
    TimeProvider clock, IAuditLogService audit) : BaseManager(http, mapper, config), IClosedSaleCorrectionService
{
    /// <summary>Öz restoranındakı bağlanmış satışın yalnız hələ düzəldilə bilən sətirlərini göstərir.</summary>
    public async Task<ClosedSaleCorrectionContext> GetContextAsync(int restaurantId, int orderId, CancellationToken token)
    {
        var scope = await RequireAsync(restaurantId, orderId, token);
        var order = await FindOrderAsync(scope, orderId, token);
        var lines = await ReadCorrectableLinesAsync(order, token);
        await RequireAsync(restaurantId, orderId, token);
        return new(restaurantId, orderId, order.TableSessionId, lines.Length > 0, lines);
    }

    /// <summary>İstifadəçi və masa kilidində ayrıca dəyişməz fərqi və auditini saxlayır; sifariş, refund və stok yazmır.</summary>
    public async Task<ClosedSaleCorrectionReceipt> RecordAsync(int restaurantId, int orderId, ClosedSaleCorrectionRequest request,
        CancellationToken token)
    {
        if (request == null || request.OrderItemId <= 0) throw new BadRequestException(ErrorCode.ClosedSaleCorrectionInvalid);
        request = request with
        {
            Reason = ClosedSaleCorrectionPolicy.Validate(request.RequestId, request.Kind, request.Reason,
                request.Quantity, request.ExpectedRemainingQuantity)
        };
        var access = await RequireAsync(restaurantId, orderId, token);
        var snapshot = await FindOrderAsync(access, orderId, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await authSessions.AcquireUserLockAsync(access.UserId);
        await tables.AcquireReservationLockAsync(restaurantId, snapshot.TableId, token);
        access = await RequireAsync(restaurantId, orderId, token);
        var order = await FindOrderAsync(access, orderId, token);
        if (order.TableId != snapshot.TableId || order.TableSessionId != snapshot.TableSessionId)
            throw new BusinessRuleException(ErrorCode.ClosedSaleCorrectionChanged);
        var existing = await corrections.Query(row => row.ActorUserId == access.UserId && row.RequestId == request.RequestId)
            .SingleOrDefaultAsync(token);
        if (existing != null)
        {
            var receipt = ReplayReceipt(existing, restaurantId, orderId, request);
            await transaction.CommitAsync(token);
            return receipt;
        }

        if (!await IsEligibleAsync(order, token))
            throw new BusinessRuleException(ErrorCode.ClosedSaleCorrectionChanged);
        var line = order.OrderItems.SingleOrDefault(row => row.Id == request.OrderItemId && !row.IsDeleted)
            ?? throw new NotFoundException(ErrorCode.OrderNotFound);
        var corrected = await CorrectionsFor(order).Where(row => row.OrderItemId == line.Id).SumAsync(row => row.Quantity, token);
        var rate = order.CommissionRatePercent!.Value;
        var amounts = ClosedSaleCorrectionPolicy.Calculate(line, rate, corrected, request.ExpectedRemainingQuantity, request.Quantity);
        var now = clock.GetUtcNow().UtcDateTime;
        if (now < order.CommissionAccruedAt)
            throw new BusinessRuleException(ErrorCode.ClosedSaleCorrectionChanged);
        var entry = new ClosedSaleCorrection
        {
            ActorUserId = access.UserId, RequestId = request.RequestId, RestaurantId = restaurantId,
            TableSessionId = order.TableSessionId!.Value, OrderId = orderId, OrderItemId = line.Id,
            SalesWaiterId = order.CommissionWaiterId!.Value, ExpectedRemainingQuantity = request.ExpectedRemainingQuantity, Quantity = request.Quantity,
            Kind = request.Kind, Reason = request.Reason, SalesReduction = amounts.Sales, CommissionRate = rate, CommissionReduction = amounts.Commission,
            RecordedAtUtc = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc)
        };
        await corrections.Add(entry);
        await corrections.SaveChangesAsync();
        await audit.RecordRestaurantActionAsync(restaurantId, AuditActions.ClosedSaleCorrected, new
        {
            correctionId = entry.Id, entry.RequestId, entry.TableSessionId, entry.OrderItemId, entry.Kind,
            entry.Quantity, entry.SalesWaiterId, salesAdjustment = -amounts.Sales, commissionAdjustment = -amounts.Commission
        }, AuditEntityTypes.Order, orderId);
        await RequireAsync(restaurantId, orderId, token);
        await transaction.CommitAsync(token);
        return ToReceipt(entry);
    }

    /// <summary>Uyğun hesabın sətirlərini əvvəlki düzəlişlərin ümumi sayı ilə müqayisə edir.</summary>
    private async Task<ClosedSaleCorrectionLine[]> ReadCorrectableLinesAsync(Order order, CancellationToken token)
    {
        if (!await IsEligibleAsync(order, token)) return [];

        var counts = await CorrectionsFor(order).GroupBy(row => row.OrderItemId)
            .Select(group => new { Id = group.Key, Quantity = group.Sum(row => row.Quantity) })
            .ToDictionaryAsync(row => row.Id, row => row.Quantity, token);
        return order.OrderItems.Where(line => !line.IsDeleted)
            .Select(line => new ClosedSaleCorrectionLine(line.Id, line.NameSnapshot,
                ClosedSaleCorrectionPolicy.OriginalQuantity(line) - counts.GetValueOrDefault(line.Id),
                line.UnitPriceSnapshot, order.CommissionRatePercent!.Value))
            .Where(line => line.RemainingQuantity > 0).OrderBy(line => line.OrderItemId).ToArray();
    }

    /// <summary>Eyni UUID-nin nəticəsini yalnız əvvəl saxlanmış restoran, sifariş və normallaşdırılmış body uyğun gələndə qaytarır.</summary>
    private static ClosedSaleCorrectionReceipt ReplayReceipt(ClosedSaleCorrection existing, int restaurantId, int orderId,
        ClosedSaleCorrectionRequest request)
    {
        var recorded = new ClosedSaleCorrectionRequest(existing.RequestId, existing.OrderItemId, existing.Quantity,
            existing.ExpectedRemainingQuantity, existing.Kind, existing.Reason);
        if (existing.RestaurantId != restaurantId || existing.OrderId != orderId || recorded != request)
            throw new BusinessRuleException(ErrorCode.ClosedSaleCorrectionRequestConflict);
        return ToReceipt(existing);
    }

    /// <summary>İtmiş cavabdan sonra yalnız həmin müəllifə, eyni restoranda və canlı icazə ilə saxlanmış nəticəni verir.</summary>
    public async Task<ClosedSaleCorrectionReceipt> GetByRequestAsync(int restaurantId, int orderId, Guid requestId, CancellationToken token)
    {
        if (requestId == Guid.Empty) throw new BadRequestException(ErrorCode.ClosedSaleCorrectionInvalid);
        var scope = await RequireAsync(restaurantId, orderId, token);
        await FindOrderAsync(scope, orderId, token);
        var entry = await corrections.Query(row => row.ActorUserId == scope.UserId && row.RestaurantId == restaurantId &&
            row.OrderId == orderId && row.RequestId == requestId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ClosedSaleCorrectionRequestNotFound);
        await RequireAsync(restaurantId, orderId, token);
        return ToReceipt(entry);
    }

    /// <summary>Mövcud Manager və ManagePayments sərhədini cari cihaz sessiyası və canlı restoran təyinatı ilə tətbiq edir.</summary>
    private async Task<WorkspaceOrderScope> RequireAsync(int restaurantId, int orderId, CancellationToken token)
    {
        if (restaurantId <= 0 || orderId <= 0) throw new BadRequestException(ErrorCode.ClosedSaleCorrectionInvalid);
        EnsureCurrentUserCanAccessRestaurant(restaurantId);
        var principal = HttpContextAccessor.HttpContext?.User;
        var headers = HttpContextAccessor.HttpContext!.Request.Headers;
        var manager = (int)RoleCode.Manager;
        if (GetCurrentRoleId() != manager || GetCurrentRoleId(restaurantId) != manager ||
            headers[RequestHeaderNames.ActiveRestaurantId].ToString() != restaurantId.ToString(CultureInfo.InvariantCulture) ||
            headers[RequestHeaderNames.ActiveRoleId].ToString() != manager.ToString(CultureInfo.InvariantCulture))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var userId = GetCurrentUserId();
        if (principal?.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(AuthenticationClaimTypes.SessionVersion), out var version) ||
            GetCurrentSessionId() is not { Length: > 0 } sessionId ||
            !await users.Query(row => row.Id == userId && row.IsActive && row.RoleId == manager && row.SessionVersion == version).AnyAsync(token) ||
            !await authSessions.HasActiveUserSessionAsync(userId, sessionId, clock.GetUtcNow().UtcDateTime))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var scope = new WorkspaceOrderScope(userId, RoleCode.Manager, restaurantId);
        if (await orders.GetTimeZoneAsync(scope, token) == null ||
            !await permissions.Query(row => row.RoleId == manager && row.PermissionId == (int)PermissionCode.ManagePayments &&
                !row.Permission.IsDeleted).AnyAsync(token))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return scope;
    }

    /// <summary>İlkin sifarişi yalnız icazəli restoranın öz masası və sessiyası ilə birlikdə oxuyur.</summary>
    private async Task<Order> FindOrderAsync(WorkspaceOrderScope scope, int orderId, CancellationToken token)
        => await orders.GetByIdAsync(scope, orderId, token) ?? throw new NotFoundException(ErrorCode.OrderNotFound);

    /// <summary>Həqiqi bağlanışda yaranan tarixi faiz nüsxəsi olmayan sifarişə yeni faiz uydurmur.</summary>
    private async Task<bool> IsEligibleAsync(Order order, CancellationToken token)
    {
        var served = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served);
        var closedOrder = StatusIds.Build(StatusType.Order, (int)OrderStatus.Closed);
        var closedSession = StatusIds.TableSession(TableSessionStatus.Closed);
        if (order.TableSessionId is not > 0 || order.CommissionWaiterId is not > 0 ||
            order.CommissionAccruedAt == null || !ServiceCommissionPolicy.IsValidRate(order.CommissionRatePercent) ||
            (order.StatusId != served && order.StatusId != closedOrder))
            return false;
        return await sessions.Query(row => row.Id == order.TableSessionId && row.RestaurantId == order.RestaurantId &&
            row.TableId == order.TableId && row.ReservationId == order.ReservationId &&
            row.StatusId == closedSession && row.ClosedAt == order.CommissionAccruedAt).AnyAsync(token);
    }

    /// <summary>Əvvəlki düzəliş cəmini həmin sifarişin dəyişməz sətirlərindən oxuyur.</summary>
    private IQueryable<ClosedSaleCorrection> CorrectionsFor(Order order)
        => corrections.Query(row => row.OrderId == order.Id && row.RestaurantId == order.RestaurantId && row.TableSessionId == order.TableSessionId);

    /// <summary>Qəbzi cari qiymətlərə baxmadan saxlanmış mənfi fərqdən və orijinal UUID-dən qurur.</summary>
    private static ClosedSaleCorrectionReceipt ToReceipt(ClosedSaleCorrection row)
        => new(row.Id, row.RequestId, row.RestaurantId, row.TableSessionId, row.OrderId, row.OrderItemId, row.SalesWaiterId,
            row.Quantity, row.ExpectedRemainingQuantity - row.Quantity, -row.SalesReduction, -row.CommissionReduction,
            row.Kind, row.Reason, row.RecordedAtUtc);
}
