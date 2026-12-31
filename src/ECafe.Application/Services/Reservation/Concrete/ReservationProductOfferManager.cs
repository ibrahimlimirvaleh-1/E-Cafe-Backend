using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Item;
using ECafe.Application.Repositories.Reservation;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repository;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Shared.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed partial class ReservationProductOfferManager(IReservationRepository reservations, IRestaurantRepository restaurants,
    ITableRepository tables, IItemRepository menu, IBaseRepository<ReservationSelectionRevision> selections,
    IBaseRepository<ReservationProductOffer> offers, IBaseRepository<ReservationProductConsent> consents,
    ReservationSelectionAccess selectionAccess, ReservationProductOfferAccess access, ReservationProductOfferTerms terms,
    IApplicationDbTransactionFactory transactions, TimeProvider clock, RestaurantPackageAccess packageAccess) : IReservationProductOfferService
{
    public async Task<ReservationProductOfferContext> GetAsync(int reservationId, int? restaurantId, ReservationOfferAudience audience, CancellationToken token)
    {
        var reservation = await LoadAsync(reservationId, restaurantId, audience, token);
        var result = await ContextAsync(reservation, audience, token);
        // Xüsusən ofisiantın sessiya təyinatı və OPEN vəziyyəti uzun oxunuşdan sonra da qüvvədə qalmalıdır.
        await LoadAsync(reservationId, restaurantId, audience, token);
        return result;
    }

    public async Task<PaginatedList<ReservationProductConsentHistoryResponse>> HistoryAsync(int reservationId, int? restaurantId,
        ReservationOfferAudience audience, int pageIndex, int pageSize, CancellationToken token)
    {
        if (pageIndex <= 0 || pageSize is <= 0 or > 100 || (long)(pageIndex - 1) * pageSize > int.MaxValue)
            throw new BadRequestException(ErrorCode.ProductOfferRequestInvalid);
        var reservation = await LoadAsync(reservationId, restaurantId, audience, token);
        RequirePhysicalArrival(reservation);
        var context = await ContextAsync(reservation, audience, token);
        var query = consents.Query(row => row.ReservationId == reservation.Id);
        var count = await query.CountAsync(token);
        var rows = await query.OrderByDescending(row => row.Id).Skip((pageIndex - 1) * pageSize).Take(pageSize)
            .Include(row => row.Offer).ThenInclude(row => row.Lines).ToListAsync(token);
        await access.RequireAsync(restaurantId, audience, token);
        return new(rows.Select(row => new ReservationProductConsentHistoryResponse(ReservationProductOfferMapper.Consent(row),
            context.ConsentCurrent && context.Consent?.Id == row.Id)).ToList(), count, pageIndex, pageSize);
    }

    public async Task<ReservationProductQuoteReceipt> QuoteRequestAsync(int reservationId, Guid requestId, CancellationToken token)
    {
        ValidateRequestId(requestId);
        var reservation = await LoadAsync(reservationId, null, ReservationOfferAudience.Customer, token);
        RequirePhysicalArrival(reservation);
        var row = await offers.Query(row => row.ReservationId == reservationId && row.RequestId == requestId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ProductOfferRequestNotFound);
        var result = new ReservationProductQuoteReceipt(requestId, row.Id, row.Revision,
            await ContextAsync(reservation, ReservationOfferAudience.Customer, token));
        await access.RequireAsync(null, ReservationOfferAudience.Customer, token);
        return result;
    }

    public async Task<ReservationProductConsentReceipt> ConsentRequestAsync(int reservationId, Guid requestId, CancellationToken token)
    {
        ValidateRequestId(requestId);
        var reservation = await LoadAsync(reservationId, null, ReservationOfferAudience.Customer, token);
        RequirePhysicalArrival(reservation);
        var row = await consents.Query(row => row.ReservationId == reservationId && row.RequestId == requestId)
            .Include(row => row.Offer).ThenInclude(row => row.Lines).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ProductOfferRequestNotFound);
        var result = new ReservationProductConsentReceipt(requestId, ReservationProductOfferMapper.Consent(row),
            await ContextAsync(reservation, ReservationOfferAudience.Customer, token));
        await access.RequireAsync(null, ReservationOfferAudience.Customer, token);
        return result;
    }

    /// <summary>Own customer/restaurant serhedini SQL-de tetbiq edir; waiter yalniz ozune teyin edilmis aciq reserved sessiyani oxuyur.</summary>
    private async Task<Domain.Entities.Reservation> LoadAsync(int reservationId, int? restaurantId, ReservationOfferAudience audience, CancellationToken token)
    {
        if (reservationId <= 0 || restaurantId is <= 0) throw new BadRequestException(ErrorCode.ProductOfferRequestInvalid);
        var actor = await access.RequireAsync(restaurantId, audience, token);
        var query = reservations.Query(row => row.Id == reservationId &&
            (restaurantId.HasValue ? row.RestaurantId == restaurantId : row.CustomerUserId == actor));
        if (audience == ReservationOfferAudience.AssignedWaiter)
            query = query.Where(row => row.TableSessions.Any(session => !session.IsDeleted && session.ReservationId == row.Id &&
                session.RestaurantId == row.RestaurantId && session.TableId == row.TableId && session.CustomerUserId == row.CustomerUserId &&
                session.WaiterUserId == actor && session.ClosedAt == null && session.StatusId == StatusIds.TableSession(TableSessionStatus.Open)));
        return await query.Include(row => row.TableSessions).Include(row => row.Table).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ReservationNotFound);
    }

    /// <summary>Yalniz son A versiyasini setirleri ile yukleyir; tarixce ve snapshotlar yazilmir.</summary>
    private Task<ReservationSelectionRevision?> SelectionAsync(int reservationId, CancellationToken token)
        => selections.Query(row => row.ReservationId == reservationId).OrderByDescending(row => row.Revision)
            .Include(row => row.Lines).FirstOrDefaultAsync(token);

    /// <summary>Son teklifi immutable setirleri ile oxuyur; GET teklifi ozbasina yenilemir.</summary>
    private Task<ReservationProductOffer?> LatestAsync(int reservationId, CancellationToken token)
        => offers.Query(row => row.ReservationId == reservationId).OrderByDescending(row => row.Revision)
            .Include(row => row.Lines).FirstOrDefaultAsync(token);

    /// <summary>Gəliş, xidmət intervalı və aktiv restoran şərtlərini paketdəki yazı hüququndan ayrıca yoxlayır.</summary>
    private async Task<ErrorCode?> LifecycleBlockAsync(Domain.Entities.Reservation row, ReservationSelectionRevision? selection, CancellationToken token)
    {
        if (!row.ArrivedAt.HasValue) return ErrorCode.ProductOfferArrivalRequired;
        if (selection is null || selection.Lines.Count == 0) return ErrorCode.ProductOfferEmpty;
        if (!ReservationProductOfferPolicy.LifecycleOpen(row, clock.GetUtcNow().UtcDateTime) ||
            !await selectionAccess.RestaurantAvailableAsync(row.RestaurantId, token) ||
            !await reservations.IsWithinReservationServiceIntervalAsync(row.RestaurantId, row.Id, clock.GetUtcNow().UtcDateTime, token))
            return ErrorCode.ProductOfferUnavailable;
        return null;
    }

    /// <summary>Əvvəlki axın yoxlaması keçibsə, yalnız yeni təklif və razılıq üçün sifariş modulunu tələb edir.</summary>
    private async Task<ErrorCode?> NewWriteBlockAsync(int restaurantId, ErrorCode? lifecycleBlock, CancellationToken token)
        => lifecycleBlock ?? (await packageAccess.AllowsNewOrdersAsync(restaurantId, token) ? null : ErrorCode.PackageModuleUnavailable);

    /// <summary>Saxlanmış razılığın etibarlılığını yeni yazı hüququndan ayırır və tarixçəni oxunaqlı saxlayır.</summary>
    private async Task<ReservationProductOfferContext> ContextAsync(Domain.Entities.Reservation reservation, ReservationOfferAudience audience, CancellationToken token)
    {
        var selection = await SelectionAsync(reservation.Id, token);
        var lifecycleBlock = await LifecycleBlockAsync(reservation, selection, token);
        if (!reservation.ArrivedAt.HasValue)
            return new(reservation.Id, reservation.RestaurantId, selection?.Revision ?? 0, false, false, false, false, false,
                nameof(ErrorCode.ProductOfferArrivalRequired), null, null, false);
        var latest = await LatestAsync(reservation.Id, token);
        var lastConsent = await consents.Query(row => row.ReservationId == reservation.Id).OrderByDescending(row => row.Id)
            .Include(row => row.Offer).ThenInclude(row => row.Lines).FirstOrDefaultAsync(token);
        var fresh = latest is not null && selection is not null
            ? await terms.BuildAsync(reservation.RestaurantId, selection, latest.Lines.Where(row => row.ExcludedByCustomer).Select(row => row.ItemId).ToArray(), token) : null;
        var termsCurrent = latest is not null && fresh is not null && latest.SelectionRevision == selection!.Revision && latest.TermsHash == fresh.TermsHash;
        var consentCurrent = lifecycleBlock is null && termsCurrent && lastConsent is not null && lastConsent.OfferId == latest!.Id;
        var writeBlock = await NewWriteBlockAsync(reservation.RestaurantId, lifecycleBlock, token);
        var canWrite = audience == ReservationOfferAudience.Customer && writeBlock is null;
        var reason = writeBlock ?? (latest is not null && !termsCurrent ? ErrorCode.ProductOfferChanged :
            latest is not null && !latest.Lines.Any(row => row.Included) ? ErrorCode.ProductOfferEmpty : (ErrorCode?)null);
        return new(reservation.Id, reservation.RestaurantId, selection?.Revision ?? 0, true, lifecycleBlock is null,
            canWrite, canWrite && termsCurrent && !consentCurrent && latest!.Lines.Any(row => row.Included), false,
            reason?.ToString(), latest is null ? null : ReservationProductOfferMapper.Offer(latest, termsCurrent),
            lastConsent is null ? null : ReservationProductOfferMapper.Consent(lastConsent), consentCurrent);
    }

    /// <summary>Tarixi qeyd olsa bele gelisden evvel B teklif ve raziliq melumatlarini acmir.</summary>
    private static void RequirePhysicalArrival(Domain.Entities.Reservation row)
    {
        if (!row.ArrivedAt.HasValue) throw new BusinessRuleException(ErrorCode.ProductOfferArrivalRequired);
    }

    /// <summary>UUID olmadan netice lookup-u yeni niyyet yaratmir ve saga sola record axtarmir.</summary>
    private static void ValidateRequestId(Guid id)
    {
        if (id == Guid.Empty) throw new BadRequestException(ErrorCode.ProductOfferRequestInvalid);
    }
}
