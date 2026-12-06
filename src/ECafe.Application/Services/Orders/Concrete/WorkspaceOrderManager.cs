using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Order;
using ECafe.Application.DTOs.Lookup;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Domain.Services;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace ECafe.Application.Services.Orders.Concrete;

public sealed class WorkspaceOrderManager(IHttpContextAccessor accessor, IMapper mapper, IConfiguration configuration,
    IWorkspaceOrderRepository orders, ITableSessionRepository sessions, TimeProvider clock, ITextLocalizer localizer)
    : BaseManager(accessor, mapper, configuration), IWorkspaceOrderService
{
    /// <summary>Canli restoran girisini yoxlayir ve faktiki yaratma kataloqunun secimlerini sorgunun dilinde qaytarir; sifaris yaratma icazesi vermir.</summary>
    public async Task<IReadOnlyList<LookupItemResponse>> GetSourcesAsync(int restaurantId, CancellationToken cancellationToken)
    {
        var scope = CreateScope(restaurantId);
        await RequireAccessAsync(scope, cancellationToken);
        var result = OrderCreationCapabilities.All.Select(capability => new LookupItemResponse
        {
            Id = capability.SourceId, Code = capability.Code,
            Name = localizer.Get("ui.panelOrders.source." + capability.Code, capability.Code)
        }).ToArray();
        await RequireAccessAsync(scope, cancellationToken);
        return result;
    }

    /// <summary>Filial seciminde cari rolun canli teyinati olan restoranlari oxuyur; diger rollara ve sexsi melumatlara giris vermir.</summary>
    public async Task<PaginatedList<WorkspaceRestaurantOption>> GetRestaurantsAsync(WorkspaceRestaurantRequest request,
        CancellationToken cancellationToken)
    {
        if (request.RestaurantId is <= 0 || request.Search?.Trim().Length > WorkspaceOrderFilterFactory.MaxSearchLength)
            throw new BadRequestException(ErrorCode.InvalidOrderRequest);
        var scope = IsCurrentUserSuperAdmin() ? new WorkspaceOrderScope(GetCurrentUserId(), RoleCode.SuperAdmin, 0)
            : CreateScope(GetRequiredCurrentRestaurantId());
        if (scope.Role != RoleCode.SuperAdmin) await RequireAccessAsync(scope, cancellationToken);
        var page = await orders.GetRestaurantsAsync(scope, request, cancellationToken);
        if (scope.Role != RoleCode.SuperAdmin) await RequireAccessAsync(scope, cancellationToken);
        return page;
    }

    /// <summary>Secilmis restoranin sifarislerini yalniz oxuyur; stok, audit, odenis ve sifaris statusunu deyismir.</summary>
    public async Task<PaginatedList<WorkspaceOrderListItem>> GetPageAsync(int restaurantId, WorkspaceOrderRequest request,
        CancellationToken cancellationToken)
    {
        var scope = CreateScope(restaurantId);
        var timeZone = await RequireAccessAsync(scope, cancellationToken);
        var filter = WorkspaceOrderFilterFactory.Create(request, timeZone, clock.GetUtcNow());
        var page = await orders.GetPageAsync(scope, filter, cancellationToken);
        await RequireAccessAsync(scope, cancellationToken);
        return page;
    }

    /// <summary>Sifaris, masa sessiyasi ve butun masanin hesabini ayri qaytarir; eyni izlenmesiz hesab oxunusundan istifade edir ve hec bir statusu deyismir.</summary>
    public async Task<WorkspaceOrderDetailResponse> GetByIdAsync(int restaurantId, int orderId, CancellationToken cancellationToken)
    {
        var scope = CreateScope(restaurantId);
        var timeZone = await RequireAccessAsync(scope, cancellationToken);
        if (orderId <= 0) throw new BadRequestException(ErrorCode.InvalidOrderId);
        var order = await orders.GetByIdAsync(scope, orderId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.OrderNotFound);
        WorkspaceOrderBillResponse? bill = null;
        WorkspaceOrderSessionResponse? sessionResponse = null;
        if (order.TableSessionId.HasValue)
        {
            var session = await sessions.GetForBillingAsync(order.TableSessionId.Value, false, cancellationToken);
            if (session == null || session.IsDeleted || session.Id != order.TableSessionId.Value ||
                session.RestaurantId != restaurantId || session.TableId != order.TableId ||
                session.ReservationId != order.ReservationId)
                throw new NotFoundException(ErrorCode.OrderNotFound);
            sessionResponse = new(session.Id, session.StatusId, session.OpenedAt, session.ClosedAt);
            try
            {
                var calculated = TableSessionBillingPolicy.Calculate(session);
                bill = new(calculated.TotalAmount, calculated.DepositCreditAmount, calculated.PaidAmount,
                    calculated.RemainingAmount, calculated.HasPendingPayment, calculated.RequiresReview);
            }
            catch (BusinessRuleException exception) when (exception.Code == ErrorCode.SessionBillInvalid)
            {
                bill = new(null, null, null, null, false, true);
            }
        }
        await RequireAccessAsync(scope, cancellationToken);
        return WorkspaceOrderMapper.Detail(order, bill, timeZone, sessionResponse);
    }

    /// <summary>Ofisiant ve metbexin umumi siyahiya daxil olmasini redd edir; secilmis restoran kontekstini mecburi saxlayir.</summary>
    private WorkspaceOrderScope CreateScope(int restaurantId)
    {
        if (restaurantId <= 0) throw new BadRequestException(ErrorCode.InvalidRestaurantId);
        EnsureCurrentUserCanAccessRestaurant(restaurantId);
        var role = (RoleCode)GetCurrentRoleId(restaurantId);
        if (role is not (RoleCode.SuperAdmin or RoleCode.Owner or RoleCode.Manager) ||
            role == RoleCode.SuperAdmin && !IsCurrentUserSuperAdmin())
            throw new ForbiddenException(ErrorCode.AccessDenied);
        return new(GetCurrentUserId(), role, restaurantId);
    }

    /// <summary>JWT-den elave canli hesab ve restoran rolu teleb edir; uzun oxuma bitende deaktiv teyinati tekrar yoxlayir.</summary>
    private async Task<string> RequireAccessAsync(WorkspaceOrderScope scope, CancellationToken token)
    {
        var timeZone = await orders.GetTimeZoneAsync(scope, token) ?? throw new ForbiddenException(ErrorCode.AccessDenied);
        return RestaurantTimeZoneConverter.GetIanaTimeZoneId(timeZone);
    }
}
