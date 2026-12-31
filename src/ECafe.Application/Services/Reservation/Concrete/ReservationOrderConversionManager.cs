using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Item;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.Reservation;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed partial class ReservationOrderConversionManager(IReservationRepository reservations, IOrderRepository orders,
    IBaseRepository<ReservationOrderConversion> conversions, IBaseRepository<RolePermission> permissions,
    ReservationProductOfferAccess access, IReservationProductOfferService productOffers, IUserRefreshTokenRepository sessions,
    IRestaurantRepository restaurants, ITableRepository tables, IItemRepository menu, IApplicationDbTransactionFactory transactions,
    IAuditLogService audit, IOptions<OrderCreationOptions> limits, TimeProvider clock, RestaurantPackageAccess packageAccess) : IReservationOrderConversionService
{
    public async Task<ReservationOrderConversionContext> GetAsync(int reservationId, int? restaurantId, ReservationOfferAudience audience, CancellationToken token)
    {
        var (reservation, actor) = await LoadAsync(reservationId, restaurantId, audience, token);
        var result = await ContextAsync(reservation, actor, audience, token);
        await ValidateReadAsync(reservationId, restaurantId, audience, result, token);
        return result;
    }

    public async Task<ReservationOrderConversionReceipt> GetRequestAsync(int restaurantId, int reservationId, Guid requestId, CancellationToken token)
    {
        if (requestId == Guid.Empty) throw new BadRequestException(ErrorCode.ConversionRequestInvalid);
        var (reservation, actor) = await LoadAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, token);
        var row = await BindingAsync(reservation.Id, token);
        if (row is null || row.RequestId != requestId) throw new NotFoundException(ErrorCode.ConversionRequestNotFound);
        var context = await ExistingContextAsync(reservation, actor, ReservationOfferAudience.AssignedWaiter, row, token);
        await ValidateReadAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, context, token);
        return new(requestId, true, context);
    }

    /// <summary>B-nin canli actual-role/account/device yoxlamasini tekrar istifade edir; C waiter ucun movcud ManageOrders da teleb olunur.</summary>
    private async Task<int> RequireAsync(int? restaurantId, ReservationOfferAudience audience, CancellationToken token)
    {
        var actor = await access.RequireAsync(restaurantId, audience, token);
        if (audience == ReservationOfferAudience.AssignedWaiter && !await permissions.Query(row => row.RoleId == (int)RoleCode.Waiter &&
                row.PermissionId == (int)PermissionCode.ManageOrders).AnyAsync(token)) throw new ForbiddenException(ErrorCode.AccessDenied);
        return actor;
    }

    /// <summary>Tarixi netice ucun OPEN teleb etmir, amma waiter yalniz ozune teyin edilmis matching reserved sessiyani oxuyur.</summary>
    private async Task<(Domain.Entities.Reservation Reservation, int Actor)> LoadAsync(int id, int? restaurantId, ReservationOfferAudience audience, CancellationToken token)
    {
        if (id <= 0 || restaurantId is <= 0) throw new BadRequestException(ErrorCode.ConversionRequestInvalid);
        var actor = await RequireAsync(restaurantId, audience, token);
        var query = reservations.Query(row => row.Id == id && (restaurantId.HasValue ? row.RestaurantId == restaurantId : row.CustomerUserId == actor));
        if (audience == ReservationOfferAudience.AssignedWaiter)
            query = query.Where(row => row.TableSessions.Any(session => !session.IsDeleted && session.ReservationId == row.Id &&
                session.RestaurantId == row.RestaurantId && session.CustomerUserId == row.CustomerUserId && session.WaiterUserId == actor));
        var reservation = await query.Include(row => row.TableSessions).ThenInclude(row => row.Payments).Include(row => row.Table)
            .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReservationNotFound);
        return (reservation, actor);
    }

    /// <summary>Reservation-level tek immutable baglantini soft-delete olunmayan ayri ledger-den oxuyur.</summary>
    private Task<ReservationOrderConversion?> BindingAsync(int id, CancellationToken token)
        => conversions.Query(row => row.ReservationId == id).Include(row => row.Consent).ThenInclude(row => row.Offer)
            .ThenInclude(row => row.Lines).SingleOrDefaultAsync(token);

    /// <summary>Ilk conversion ucun faktiki eylesme ve uygun OPEN sessiyani teleb edir; tarixi replay bunu cagirmaz.</summary>
    private static TableSession? OpenSession(Domain.Entities.Reservation reservation, int actor, ReservationOfferAudience audience)
        => reservation.TableSessions.Where(session => !session.IsDeleted && session.ReservationId == reservation.Id &&
            session.RestaurantId == reservation.RestaurantId && session.TableId == reservation.TableId &&
            session.CustomerUserId == reservation.CustomerUserId && (audience != ReservationOfferAudience.AssignedWaiter || session.WaiterUserId == actor) &&
            session.ClosedAt == null && session.StatusId == StatusIds.TableSession(TableSessionStatus.Open)).OrderByDescending(row => row.Id).FirstOrDefault();

    /// <summary>Cari razılığı saxlayır, yeni çevirmə üçün paket hüququnu yoxlayır; yaradılmış sifariş tarixçəsini bu şərtlərdən ayırır.</summary>
    private async Task<ReservationOrderConversionContext> ContextAsync(Domain.Entities.Reservation reservation, int actor, ReservationOfferAudience audience, CancellationToken token)
    {
        if (await BindingAsync(reservation.Id, token) is { } existing) return await ExistingContextAsync(reservation, actor, audience, existing, token);
        var session = OpenSession(reservation, actor, audience);
        if (!reservation.ArrivedAt.HasValue || !reservation.SeatedAt.HasValue || reservation.StatusId != StatusIds.Reservation(ReservationStatus.Seated) || session is null)
            return new(reservation.Id, reservation.RestaurantId, session?.Id, false, nameof(ErrorCode.ConversionUnavailable), null, null, false);
        var offer = await productOffers.GetAsync(reservation.Id, audience == ReservationOfferAudience.Customer ? null : reservation.RestaurantId, audience, token);
        var consent = offer.ConsentCurrent ? offer.Consent : null;
        if (!await packageAccess.AllowsNewOrdersAsync(reservation.RestaurantId, token))
            return new(reservation.Id, reservation.RestaurantId, session.Id, false, nameof(ErrorCode.PackageModuleUnavailable), consent, null, false);
        var eligible = offer.ConsentCurrent && offer.Consent is not null && offer.Consent.ActorUserId == reservation.CustomerUserId &&
            ReservationOrderConversionPolicy.CanMaterialize(offer.Consent, limits.Value) && !session.Payments.Any(row => !row.IsDeleted &&
                (row.PaymentStatusId == StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Pending) || row.RequiresRefund));
        return new(reservation.Id, reservation.RestaurantId, session.Id, eligible && audience == ReservationOfferAudience.AssignedWaiter,
            eligible ? null : nameof(ErrorCode.ConversionConsentChanged), consent, null, false);
    }

    /// <summary>Baglanmis/legv edilmis sifarisi de tarixi accepted qiymeti ile qaytarir; cari hesabi original accepted cemle qarismir.</summary>
    private async Task<ReservationOrderConversionContext> ExistingContextAsync(Domain.Entities.Reservation reservation, int actor,
        ReservationOfferAudience audience, ReservationOrderConversion binding, CancellationToken token)
    {
        var order = await orders.Query().IgnoreQueryFilters().Where(row => row.Id == binding.OrderId && row.ReservationId == reservation.Id &&
            row.RestaurantId == reservation.RestaurantId && row.TableSessionId == binding.TableSessionId && row.CustomerUserId == reservation.CustomerUserId)
            .Include(row => row.OrderItems).SingleOrDefaultAsync(token);
        if (order is null || order.IsDeleted || binding.Consent.ReservationId != reservation.Id || binding.Consent.ActorUserId != reservation.CustomerUserId)
            throw new BusinessRuleException(ErrorCode.ConversionResultUnavailable);
        EnsureBindingRead(reservation, actor, audience, binding, order.TableId);
        var session = reservation.TableSessions.SingleOrDefault(row => row.Id == binding.TableSessionId);
        var canAct = audience == ReservationOfferAudience.AssignedWaiter && session is { IsDeleted: false, ClosedAt: null } &&
            session.StatusId == StatusIds.TableSession(TableSessionStatus.Open) && session.WaiterUserId == actor && order.WaiterUserId == actor;
        var canSend = canAct && !order.UsesWaiterPreparation &&
            order.StatusId == StatusIds.Build(StatusType.Order, (int)OrderStatus.Created) && order.ClosedAt is null && order.SentToKitchenAt is null &&
            order.OrderItems.Any(row => !row.IsDeleted && row.Quantity > row.CancelledQuantity);
        var mappedOrder = OrderResponseMapper.Map(order, false, false, false);
        var response = new ReservationOrderConversionResponse(binding.Id, reservation.Id, binding.RequestId, binding.CreatedAt,
            binding.ActorUserId, binding.TableSessionId, ReservationProductOfferMapper.Consent(binding.Consent),
            mappedOrder with { CanMarkServed = false, CanMarkReadyByWaiter = canAct && mappedOrder.CanMarkReadyByWaiter });
        return new(reservation.Id, reservation.RestaurantId, binding.TableSessionId, false, ReservationOrderConversionPolicy.AlreadyExists, null, response, canSend);
    }

    /// <summary>Historical replay de waiter assignment-i ve binding-in exact reservation/customer/table aidiyyetini saxlayir.</summary>
    private static void EnsureBindingRead(Domain.Entities.Reservation reservation, int actor, ReservationOfferAudience audience, ReservationOrderConversion binding, int tableId)
    {
        if (audience != ReservationOfferAudience.AssignedWaiter) return;
        if (!reservation.TableSessions.Any(row => !row.IsDeleted && row.Id == binding.TableSessionId && row.ReservationId == reservation.Id &&
            row.RestaurantId == reservation.RestaurantId && row.TableId == tableId && row.CustomerUserId == reservation.CustomerUserId && row.WaiterUserId == actor))
            throw new NotFoundException(ErrorCode.ReservationNotFound);
    }

    /// <summary>Uzun oxunusdan sonra canli profile ve waiter assignment yeniden yoxlanir; kohne netice yeni actor-a sizmir.</summary>
    private async Task ValidateReadAsync(int id, int? restaurantId, ReservationOfferAudience audience, ReservationOrderConversionContext context, CancellationToken token)
    {
        var (fresh, actor) = await LoadAsync(id, restaurantId, audience, token);
        if (context.Conversion is { } conversion)
            EnsureBindingRead(fresh, actor, audience, new() { TableSessionId = conversion.TableSessionId }, conversion.Order.TableId);
        else if (context.CanConvert && OpenSession(fresh, actor, audience)?.Id != context.TableSessionId)
            throw new BusinessRuleException(ErrorCode.ConversionUnavailable);
    }
}
