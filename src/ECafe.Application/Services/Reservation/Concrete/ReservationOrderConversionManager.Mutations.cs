using System.Data;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed partial class ReservationOrderConversionManager
{
    public async Task<ReservationOrderConversionReceipt> ConvertAsync(int restaurantId, int reservationId,
        CreateReservationOrderConversionRequest request, CancellationToken token)
    {
        var hash = ReservationOrderConversionPolicy.Fingerprint(request);
        var (snapshot, actor) = await LoadAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await sessions.AcquireUserLockAsync(actor);
        await RequireAsync(restaurantId, ReservationOfferAudience.AssignedWaiter, token);
        await restaurants.AcquireScheduleLockAsync(restaurantId, token);
        await tables.AcquireReservationLockAsync(restaurantId, snapshot.TableId, token);
        var (reservation, currentActor) = await LoadAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, token);
        if (currentActor != actor) throw new ForbiddenException(ErrorCode.AccessDenied);
        if (await BindingAsync(reservationId, token) is { } binding)
        {
            if (binding.RequestId == request.RequestId && binding.RequestHash != hash)
                throw new BusinessRuleException(ErrorCode.ConversionRequestConflict);
            var historical = await ExistingContextAsync(reservation, actor, ReservationOfferAudience.AssignedWaiter, binding, token);
            await ValidateReadAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, historical, token);
            await transaction.CommitAsync(token);
            return new(request.RequestId, true, historical);
        }
        var usesWaiterPreparation = await packageAccess.ResolveWaiterPreparationAsync(restaurantId, token);
        if (reservation.TableId != snapshot.TableId) throw new BusinessRuleException(ErrorCode.ConversionUnavailable);
        var session = OpenSession(reservation, actor, ReservationOfferAudience.AssignedWaiter);
        if (session is null || session.Id != request.ExpectedTableSessionId) throw new BusinessRuleException(ErrorCode.ConversionUnavailable);
        // Included/excluded setirlerin hamisini B ile eyni item-then-category sirasinda bir defe kilidleyir.
        var offer = await productOffers.GetAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, token);
        if (offer.Offer is null) throw new BusinessRuleException(ErrorCode.ConversionConsentChanged);
        RequireConsent(offer.ConsentCurrent ? offer.Consent : null, request);
        await menu.LockOfferCatalogAsync(restaurantId, offer.Offer.Items.Select(row => row.ItemId).ToArray(), token);
        var candidate = await ContextAsync(reservation, actor, ReservationOfferAudience.AssignedWaiter, token);
        RequireCandidate(candidate, request);
        var accepted = candidate.CandidateConsent!;
        var order = new Order { RestaurantId = restaurantId, TableId = session.TableId, TableSessionId = session.Id,
            ReservationId = reservationId, CustomerUserId = reservation.CustomerUserId, WaiterUserId = actor,
            SourceId = OrderCreationCapabilities.Waiter.SourceId, StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Created),
            UsesWaiterPreparation = usesWaiterPreparation,
            OpenedAt = clock.GetUtcNow().UtcDateTime, OrderItems = ReservationOrderConversionPolicy.Lines(accepted, limits.Value) };
        var conversion = new ReservationOrderConversion { ReservationId = reservationId, Order = order, ConsentId = accepted.Id,
            TableSessionId = session.Id, ActorUserId = actor, RequestId = request.RequestId, RequestHash = hash, CreatedAt = clock.GetUtcNow().UtcDateTime };
        await conversions.Add(conversion);
        await conversions.SaveChangesAsync();
        await audit.RecordRestaurantActionAsync(restaurantId, AuditActions.OrderCreated,
            new { orderId = order.Id, tableSessionId = session.Id, tableId = order.TableId, lineCount = order.OrderItems.Count,
                reservationId, consentId = accepted.Id, conversionId = conversion.Id }, AuditEntityTypes.Order, order.Id);
        var result = await ContextAsync(reservation, actor, ReservationOfferAudience.AssignedWaiter, token);
        await ValidateReadAsync(reservationId, restaurantId, ReservationOfferAudience.AssignedWaiter, result, token);
        await transaction.CommitAsync(token);
        return new(request.RequestId, false, result);
    }

    /// <summary>Exact A/B/session baseline deyisirse qismen ve ya yenilenmis qiymetle Order yaratmir.</summary>
    private static void RequireCandidate(ReservationOrderConversionContext context, CreateReservationOrderConversionRequest request)
    {
        if (!context.CanConvert || context.TableSessionId != request.ExpectedTableSessionId)
            throw new BusinessRuleException(ErrorCode.ConversionConsentChanged);
        RequireConsent(context.CandidateConsent, request);
    }

    /// <summary>Ilkin oxunus ve katalog kilidinden sonraki yoxlama eyni immutable raziliq baseline-ini muqayise edir.</summary>
    private static void RequireConsent(ReservationProductConsentResponse? consent, CreateReservationOrderConversionRequest request)
    {
        if (consent is null || consent.Id != request.ConsentId || consent.OfferId != request.OfferId ||
            consent.OfferRevision != request.ExpectedOfferRevision || consent.SelectionRevision != request.ExpectedSelectionRevision)
            throw new BusinessRuleException(ErrorCode.ConversionConsentChanged);
    }
}
