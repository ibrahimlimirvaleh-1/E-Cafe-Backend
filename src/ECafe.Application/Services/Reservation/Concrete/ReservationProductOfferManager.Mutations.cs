using System.Data;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Mappings;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed partial class ReservationProductOfferManager
{
    public async Task<ReservationProductQuoteReceipt> QuoteAsync(int reservationId, CreateReservationProductQuoteRequest request, CancellationToken token)
    {
        var exclusions = ReservationProductOfferPolicy.Exclusions(request);
        var hash = ReservationProductOfferPolicy.QuoteHash(request, exclusions);
        var snapshot = await LoadAsync(reservationId, null, ReservationOfferAudience.Customer, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var reservation = await LockAsync(snapshot, token);
        RequirePhysicalArrival(reservation);
        var previous = await offers.Query(row => row.ReservationId == reservationId && row.RequestId == request.RequestId).SingleOrDefaultAsync(token);
        if (previous is not null)
        {
            if (previous.RequestHash != hash) throw new BusinessRuleException(ErrorCode.ProductOfferRequestConflict);
            var replay = new ReservationProductQuoteReceipt(request.RequestId, previous.Id, previous.Revision,
                await ContextAsync(reservation, ReservationOfferAudience.Customer, token));
            await transaction.CommitAsync(token);
            return replay;
        }
        var selection = await SelectionAsync(reservationId, token);
        await RequireNewWriteAsync(reservation, selection, token);
        var latest = await LatestAsync(reservationId, token);
        if (selection!.Revision != request.ExpectedSelectionRevision || (latest?.Revision ?? 0) != request.ExpectedOfferRevision)
            throw new BusinessRuleException(ErrorCode.ProductOfferChanged);
        ReservationProductOfferPolicy.EnsureSubset(selection, latest, exclusions);
        await menu.LockOfferCatalogAsync(reservation.RestaurantId, selection.Lines.Select(row => row.ItemId).ToArray(), token);
        var row = await terms.BuildAsync(reservation.RestaurantId, selection, exclusions, token);
        row.ReservationId = reservation.Id;
        row.Revision = request.ExpectedOfferRevision + 1;
        row.RequestId = request.RequestId;
        row.RequestHash = hash;
        row.ActorUserId = reservation.CustomerUserId;
        row.CreatedAt = clock.GetUtcNow().UtcDateTime;
        await offers.Add(row);
        try { await offers.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" })
        { throw new BusinessRuleException(ErrorCode.ProductOfferChanged); }
        var result = new ReservationProductQuoteReceipt(request.RequestId, row.Id, row.Revision,
            await ContextAsync(reservation, ReservationOfferAudience.Customer, token));
        await transaction.CommitAsync(token);
        return result;
    }

    public async Task<ReservationProductConsentReceipt> AcceptAsync(int reservationId, AcceptReservationProductOfferRequest request, CancellationToken token)
    {
        var hash = ReservationProductOfferPolicy.ConsentHash(request);
        var snapshot = await LoadAsync(reservationId, null, ReservationOfferAudience.Customer, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        var reservation = await LockAsync(snapshot, token);
        RequirePhysicalArrival(reservation);
        var previous = await consents.Query(row => row.ReservationId == reservationId && row.RequestId == request.RequestId)
            .Include(row => row.Offer).ThenInclude(row => row.Lines).SingleOrDefaultAsync(token);
        if (previous is not null)
        {
            if (previous.RequestHash != hash) throw new BusinessRuleException(ErrorCode.ProductOfferRequestConflict);
            var replay = new ReservationProductConsentReceipt(request.RequestId, ReservationProductOfferMapper.Consent(previous),
                await ContextAsync(reservation, ReservationOfferAudience.Customer, token));
            await transaction.CommitAsync(token);
            return replay;
        }
        var selection = await SelectionAsync(reservationId, token);
        await RequireNewWriteAsync(reservation, selection, token);
        var latest = await LatestAsync(reservationId, token);
        if (latest is null || latest.Id != request.OfferId || latest.Revision != request.ExpectedOfferRevision || latest.SelectionRevision != selection!.Revision)
            throw new BusinessRuleException(ErrorCode.ProductOfferChanged);
        await menu.LockOfferCatalogAsync(reservation.RestaurantId, selection!.Lines.Select(row => row.ItemId).ToArray(), token);
        var fresh = await terms.BuildAsync(reservation.RestaurantId, selection,
            latest.Lines.Where(row => row.ExcludedByCustomer).Select(row => row.ItemId).ToArray(), token);
        if (fresh.TermsHash != latest.TermsHash) throw new BusinessRuleException(ErrorCode.ProductOfferChanged);
        if (!latest.Lines.Any(row => row.Included)) throw new BusinessRuleException(ErrorCode.ProductOfferEmpty);
        if (await consents.Query(row => row.OfferId == latest.Id).AnyAsync(token))
            throw new BusinessRuleException(ErrorCode.ProductOfferAlreadyConsented);
        // Receipt ve fresh PG context eyni immutable vaxti qaytarmalidir; PG yalniz mikrosaniye saxlayir.
        var acceptedAt = clock.GetUtcNow().UtcDateTime;
        var consent = new ReservationProductConsent { ReservationId = reservationId, OfferId = latest.Id,
            RequestId = request.RequestId, RequestHash = hash, ActorUserId = reservation.CustomerUserId,
            AcceptedAt = new DateTime(acceptedAt.Ticks - acceptedAt.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc) };
        await consents.Add(consent);
        try { await consents.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" })
        { throw new BusinessRuleException(ErrorCode.ProductOfferAlreadyConsented); }
        var result = new ReservationProductConsentReceipt(request.RequestId, ReservationProductOfferMapper.Consent(consent, latest),
            await ContextAsync(reservation, ReservationOfferAudience.Customer, token));
        await transaction.CommitAsync(token);
        return result;
    }

    /// <summary>Restoran kilidi altında, saxlanmış UUID nəticəsindən sonra, yeni yazının paket və gəliş şərtlərini yoxlayır.</summary>
    private async Task RequireNewWriteAsync(Domain.Entities.Reservation reservation, ReservationSelectionRevision? selection, CancellationToken token)
    {
        var lifecycleBlock = await LifecycleBlockAsync(reservation, selection, token);
        if (await NewWriteBlockAsync(reservation.RestaurantId, lifecycleBlock, token) is { } blocked)
            throw new BusinessRuleException(blocked);
    }

    /// <summary>A/account setting sirasi ile user, restoran ve masa kilidini alir; fresh scope ve masa deyisikliyini yeniden yoxlayir.</summary>
    private async Task<Domain.Entities.Reservation> LockAsync(Domain.Entities.Reservation snapshot, CancellationToken token)
    {
        await access.LockCustomerAsync(token);
        await restaurants.AcquireScheduleLockAsync(snapshot.RestaurantId, token);
        await tables.AcquireReservationLockAsync(snapshot.RestaurantId, snapshot.TableId, token);
        var fresh = await LoadAsync(snapshot.Id, null, ReservationOfferAudience.Customer, token);
        if (fresh.RestaurantId != snapshot.RestaurantId || fresh.TableId != snapshot.TableId)
            throw new BusinessRuleException(ErrorCode.ProductOfferChanged);
        return fresh;
    }
}
