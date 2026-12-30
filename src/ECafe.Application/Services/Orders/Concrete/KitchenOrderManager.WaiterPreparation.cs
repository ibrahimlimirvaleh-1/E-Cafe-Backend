using System.Data;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Mappings;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Orders.Concrete;

public sealed partial class KitchenOrderManager
{
    /// <summary>Ofisiantın açıq sessiyasında mətbəxsiz hazırlığı bir dəfə stok, audit və statusla birlikdə saxlayır.</summary>
    public async Task<SessionOrderResponse> MarkReadyByWaiterAsync(int restaurantId, int tableSessionId, int orderId,
        CancellationToken cancellationToken = default)
    {
        if (orderId <= 0)
            throw new BadRequestException(ErrorCode.InvalidOrderId);

        var snapshot = await sessionAccess.GetMyOpenSessionAsync(restaurantId, tableSessionId, cancellationToken);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await tables.AcquireReservationLockAsync(restaurantId, snapshot.TableId, cancellationToken);
        var current = await sessionAccess.GetMyOpenSessionAsync(restaurantId, tableSessionId, cancellationToken);
        if (current.TableId != snapshot.TableId)
            throw new BusinessRuleException(ErrorCode.OrderSessionChanged);

        var actor = GetCurrentUserId();
        var openStatus = StatusIds.TableSession(TableSessionStatus.Open);
        var order = await orders.QueryTracked(value => value.Id == orderId && value.RestaurantId == restaurantId &&
                value.TableSessionId == tableSessionId && value.TableId == current.TableId &&
                value.TableSession != null && value.TableSession.RestaurantId == restaurantId &&
                value.Table.RestaurantId == restaurantId && value.TableSession.WaiterUserId == actor &&
                value.TableSession.StatusId == openStatus && value.TableSession.ClosedAt == null &&
                (value.SourceId == (int)OrderSource.Waiter || value.SourceId == (int)OrderSource.Customer &&
                    value.CustomerUserId.HasValue && value.CustomerUserId == value.TableSession.CustomerUserId))
            .Include(value => value.OrderItems).Include(value => value.Payments).Include(value => value.CancellationRequest)
            .SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException(ErrorCode.OrderNotFound);

        if (WaiterOrderPreparationPolicy.AlreadyMarkedReady(order))
        {
            await transaction.CommitAsync(cancellationToken);
            return OrderResponseMapper.Map(order);
        }

        if (!WaiterOrderPreparationPolicy.CanMarkReady(order) ||
            order.SourceId == (int)OrderSource.Customer && !await CanApproveCustomerOrderAsync(order.Id, cancellationToken))
            throw new BusinessRuleException(ErrorCode.WaiterOrderCannotMarkReady);

        var fromStatusId = order.StatusId;
        var now = clock.GetUtcNow().UtcDateTime;
        var readyAt = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
        await stock.ConsumeAsync(order, cancellationToken);
        WaiterOrderPreparationPolicy.Apply(order, actor, readyAt);
        await orders.SaveChangesAsync();
        await NotifyCustomerProgressAsync(order, OrderStatus.Ready, cancellationToken);
        await audit.RecordRestaurantActionAsync(restaurantId, AuditActions.OrderMarkedReady,
            new { orderId, tableSessionId, tableId = order.TableId, fromStatusId, toStatusId = order.StatusId,
                readyByUserId = actor, usesWaiterPreparation = true }, AuditEntityTypes.Order, order.Id);
        await transaction.CommitAsync(cancellationToken);
        return OrderResponseMapper.Map(order);
    }
}
