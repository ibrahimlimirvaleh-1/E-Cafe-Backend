using System.Data;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Notification;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Orders.Concrete;

public sealed class OrderItemCancellationManager(IHttpContextAccessor accessor, IMapper mapper, IConfiguration configuration,
    IOrderRepository orders, ITableSessionRepository sessions, ITableRepository tables, IUserRepository users,
    IUserRestaurantRepository assignments, IOrderItemCancellationRepository cancellations, IOrderStockService stock,
    IApplicationDbTransactionFactory transactions, IAuditLogService audit, INotificationService notifications, TimeProvider clock)
    : BaseManager(accessor, mapper, configuration), IOrderItemCancellationService
{
    public async Task<SessionOrderResponse> CancelForWaiterAsync(int restaurantId, int sessionId, int orderId,
        CancelOrderItemsRequest request, CancellationToken token = default)
    {
        var order = await CancelAsync(restaurantId, sessionId, orderId, request, false, token);
        return OrderResponseMapper.Map(order, OrderCancellationPolicy.CanCancel(order));
    }

    public async Task<CustomerSessionOrderResponse> CancelForCustomerAsync(int sessionId, int orderId,
        CancelOrderItemsRequest request, CancellationToken token = default)
        => CustomerOrderTrackingMapper.Map(await CancelAsync(null, sessionId, orderId, request, true, token));

    /// <summary>Sorğu və masa kilidlərində canlı aidiyyəti təkrar yoxlayır; seçim, rezervin azaldılması, hesab, audit və bildiriş eyni transaction-dadır.</summary>
    private async Task<Order> CancelAsync(int? restaurantId, int sessionId, int orderId, CancelOrderItemsRequest request, bool customer, CancellationToken token)
    {
        if (orderId <= 0) throw new BadRequestException(ErrorCode.InvalidOrderId);
        if (request == null || request.RequestId == Guid.Empty) throw new BadRequestException(ErrorCode.OrderItemCancellationInvalid);
        var reason = OrderCancellationPolicy.NormalizeReason(request.Reason);
        var snapshot = await RequireSessionAsync(restaurantId, sessionId, customer, false, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await cancellations.LockRequestAsync(snapshot.RestaurantId, request.RequestId, token);
        await tables.AcquireReservationLockAsync(snapshot.RestaurantId, snapshot.TableId, token);
        var session = await RequireSessionAsync(restaurantId, sessionId, customer, true, token);
        if (session.RestaurantId != snapshot.RestaurantId || session.TableId != snapshot.TableId)
            throw new BusinessRuleException(ErrorCode.OrderSessionChanged);
        var order = await orders.QueryTracked(row => row.Id == orderId && row.RestaurantId == session.RestaurantId && row.TableSessionId == session.Id &&
                row.TableId == session.TableId && row.Table.RestaurantId == session.RestaurantId &&
                (!row.ReservationId.HasValue || row.ReservationId == session.ReservationId) &&
                (!customer || !row.CustomerUserId.HasValue || row.CustomerUserId == GetCurrentUserId()))
            .Include(row => row.OrderItems).Include(row => row.Payments).Include(row => row.Table).Include(row => row.Restaurant)
            .Include(row => row.CancellationRequest).ThenInclude(row => row!.StockReturnLines)
            .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.OrderNotFound);
        order.TableSession = session;
        var existing = await cancellations.Query(row => row.RestaurantId == session.RestaurantId && row.RequestId == request.RequestId).SingleOrDefaultAsync(token);
        if (existing != null)
        {
            if (existing.OrderId != order.Id || existing.ActorId != GetCurrentUserId() || existing.Reason != reason ||
                !OrderItemCancellationPolicy.Matches(existing.SelectedItemsJson, request.Items))
                throw new BusinessRuleException(ErrorCode.OrderItemCancellationConflict);
            await transaction.CommitAsync(token);
            return order;
        }
        var selection = OrderItemCancellationPolicy.Select(order, request.Items);
        var json = OrderItemCancellationPolicy.Serialize(selection);
        var preparing = order.StatusId == StatusIds.Build(StatusType.Order, (int)OrderStatus.Preparing);
        var now = Now();
        if (preparing)
        {
            OrderCancellationRequestPolicy.EnsureEligible(order);
            if (order.CancellationRequest != null) throw new BusinessRuleException(ErrorCode.OrderCancellationRequestConflict);
            if (customer && (!session.WaiterUserId.HasValue ||
                await assignments.GetActiveRoleIdAsync(session.WaiterUserId.Value, session.RestaurantId) != (int)RoleCode.Waiter))
                throw new BusinessRuleException(ErrorCode.OrderCancellationWaiterUnavailable);
            OrderCancellationRequestPolicy.Request(order, customer, GetCurrentUserId(), now, reason);
            order.CancellationRequest!.SelectedItemsJson = json;
        }
        else
        {
            OrderCancellationPolicy.EnsureCanCancel(order);
            await stock.ReleaseItemsAsync(order, selection.ToDictionary(row => row.OrderItemId, row => row.Quantity), token);
            OrderItemCancellationPolicy.Apply(order, selection, GetCurrentUserId(), now, reason);
        }
        await cancellations.Add(new OrderItemCancellation { RequestId = request.RequestId, RestaurantId = order.RestaurantId, OrderId = order.Id,
            ActorId = GetCurrentUserId(), Reason = reason, SelectedItemsJson = json, RequiresKitchenDecision = preparing, CreatedAt = now });
        await orders.SaveChangesAsync();
        await audit.RecordRestaurantActionAsync(order.RestaurantId, preparing ? AuditActions.OrderItemsCancellationRequested : AuditActions.OrderItemsCancelled,
            new { orderId, tableSessionId = sessionId, request.RequestId, partial = true, preparing, items = selection, reason }, AuditEntityTypes.Order, order.Id);
        await NotifyAsync(order, session, preparing, token);
        await transaction.CommitAsync(token);
        return order;
    }

    /// <summary>Aktiv istifadəçi, canlı ofisiant rolu, masa və restoran sərhədini qoruyur; müştəri yalnız öz sessiyasına girə bilir.</summary>
    private async Task<TableSession> RequireSessionAsync(int? restaurantId, int id, bool customer, bool tracked, CancellationToken token)
    {
        if (id <= 0) throw new BadRequestException(ErrorCode.InvalidTableSessionId);
        var actor = GetCurrentUserId();
        if (!await users.Query(row => row.Id == actor && row.IsActive).AnyAsync(token)) throw new ForbiddenException(ErrorCode.AccessDenied);
        if (customer)
        {
            if (GetCurrentRoleId() != (int)RoleCode.Customer) throw new ForbiddenException(ErrorCode.AccessDenied);
        }
        else
        {
            if (restaurantId is null or <= 0) throw new BadRequestException(ErrorCode.InvalidRestaurantId);
            EnsureCurrentUserCanAccessRestaurant(restaurantId.Value);
            if (await assignments.GetActiveRoleIdAsync(actor, restaurantId.Value) != (int)RoleCode.Waiter)
                throw new ForbiddenException(ErrorCode.RestaurantServiceActionForbidden);
        }
        var query = tracked ? sessions.QueryTracked() : sessions.Query();
        return await query.Where(row => row.Id == id && (!restaurantId.HasValue || row.RestaurantId == restaurantId) &&
                !row.Table.IsDeleted && !row.Restaurant.IsDeleted && row.Table.RestaurantId == row.RestaurantId &&
                (customer ? row.CustomerUserId == actor : row.WaiterUserId == actor) &&
                (!row.ReservationId.HasValue || row.Reservation != null && !row.Reservation.IsDeleted && row.Reservation.RestaurantId == row.RestaurantId &&
                    (!customer || row.Reservation.CustomerUserId == actor)))
            .Include(row => row.Payments).SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.TableSessionNotFound);
    }

    /// <summary>Sərbəst səbəbi paylaşmadan cari ofisiant, müştəri və lazım olan mətbəx işçilərinə mövcud outbox ilə dəyişiklik bildirir.</summary>
    private async Task NotifyAsync(Order order, TableSession session, bool preparing, CancellationToken token)
    {
        var recipients = new HashSet<int>();
        if (session.CustomerUserId.HasValue) recipients.Add(session.CustomerUserId.Value);
        if (session.WaiterUserId.HasValue && await assignments.GetActiveRoleIdAsync(session.WaiterUserId.Value, order.RestaurantId) == (int)RoleCode.Waiter)
            recipients.Add(session.WaiterUserId.Value);
        if (order.SentToKitchenAt.HasValue && (!preparing || order.CancellationRequest!.StatusId == OrderCancellationRequestStatus.PendingKitchen))
            foreach (var staff in await assignments.GetActiveByRestaurantAndRolesAsync(order.RestaurantId, [(int)RoleCode.Kitchen])) recipients.Add(staff.UserId);
        recipients.Remove(GetCurrentUserId());
        var active = await users.Query(row => recipients.Contains(row.Id) && row.IsActive).Select(row => row.Id).ToListAsync(token);
        foreach (var recipient in active)
            await notifications.CreateAsync(new CreateNotificationRequest { UserId = recipient, RestaurantId = order.RestaurantId,
                TypeId = (int)(preparing ? NotificationType.OrderCancellationRequestUpdated : NotificationType.OrderCancelled),
                ChannelId = (int)NotificationChannel.InApp, Title = OrderItemCancellationTexts.Title,
                Message = OrderItemCancellationTexts.Message(order.Id), RelatedEntityType = AuditEntityTypes.Order, RelatedEntityId = order.Id,
                PayloadJson = JsonSerializer.Serialize(new { orderId = order.Id, restaurantId = order.RestaurantId, tableSessionId = session.Id,
                    section = preparing ? OrderCancellationRequestTexts.Section : OrderCancellationTexts.Section, partial = true }) });
    }

    /// <summary>İlkin nəticə və təkrar cavab üçün UTC vaxtını PostgreSQL mikrosaniyə dəqiqliyinə endirir.</summary>
    private DateTime Now()
    {
        var value = clock.GetUtcNow().UtcDateTime;
        return new(value.Ticks - value.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }
}
