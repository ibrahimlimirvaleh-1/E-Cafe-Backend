using System.Data;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Repositories.Reservation;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repository;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed partial class ReservationSelectionManager(IReservationRepository reservations,
    IRestaurantRepository restaurants, ITableRepository tables, IBaseRepository<ReservationSelectionRevision> revisions,
    IBaseRepository<Domain.Entities.Item> menu, ReservationSelectionAccess access, IApplicationDbTransactionFactory transactions,
    TimeProvider clock, RestaurantPackageAccess packageAccess)
    : IReservationSelectionService, IReservationSelectionWriter
{
    /// <summary>Mehsullu yaradilisda hesab kilidini restoran kilidinden evvel alir; legv edilmis sessiya ile yaziya icaze vermir.</summary>
    public async Task LockCreationAsync(CreateReservationRequest request, CancellationToken token)
    {
        if (request.PreselectionItems is { Count: > 0 } || request.PreselectionRequestId.HasValue)
            await access.LockCustomerAsync(token);
    }

    public async Task<ReservationSelectionResponse> GetAsync(int reservationId, int? restaurantId, CancellationToken token)
    {
        var reservation = await LoadAsync(reservationId, restaurantId, token);
        var result = await MapAsync(reservation, await LatestAsync(reservation.Id, token), restaurantId.HasValue, token);
        await access.RequireAsync(restaurantId, token);
        return result;
    }

    public async Task<PaginatedList<ReservationSelectionHistoryResponse>> HistoryAsync(int reservationId, int? restaurantId,
        int pageIndex, int pageSize, CancellationToken token)
    {
        if (pageIndex <= 0 || pageSize is <= 0 or > 100 || (long)(pageIndex - 1) * pageSize > int.MaxValue)
            throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        var reservation = await LoadAsync(reservationId, restaurantId, token);
        var query = revisions.Query(row => row.ReservationId == reservation.Id);
        var count = await query.CountAsync(token);
        var rows = await query.OrderByDescending(row => row.Revision).Skip((pageIndex - 1) * pageSize).Take(pageSize)
            .Include(row => row.Lines).ToListAsync(token);
        await access.RequireAsync(restaurantId, token);
        return new(rows.Select(row => new ReservationSelectionHistoryResponse(row.Revision, row.RequestId, row.ChangedAt,
            row.Lines.OrderBy(line => line.ItemId).Select(line => new ReservationSelectionHistoryLine(line.ItemId,
                line.Name, line.InitialUnitPrice, line.Quantity, line.Note)).ToArray())).ToList(), count, pageIndex, pageSize);
    }

    public async Task<ReservationSelectionSaveResponse> GetRequestAsync(int reservationId, Guid requestId, CancellationToken token)
    {
        if (requestId == Guid.Empty) throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        var reservation = await LoadAsync(reservationId, null, token);
        var operation = await revisions.Query(row => row.ReservationId == reservationId && row.RequestId == requestId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.PreselectionRequestNotFound);
        var result = new ReservationSelectionSaveResponse(requestId, operation.Revision,
            await MapAsync(reservation, await LatestAsync(reservationId, token), false, token));
        await access.RequireAsync(null, token);
        return result;
    }

    public async Task<ReservationSelectionSaveResponse> SaveAsync(int reservationId, SaveReservationSelectionRequest request, CancellationToken token)
    {
        if (request is null || request.RequestId == Guid.Empty || request.ExpectedRevision <= 0 || request.ExpectedRevision == long.MaxValue)
            throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        var desired = ReservationSelectionRequestPolicy.Normalize(request.Items);
        var hash = ReservationSelectionRequestPolicy.Fingerprint(request.ExpectedRevision, desired);
        var snapshot = await LoadAsync(reservationId, null, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        // Hesab → restoran → masa sırası ayar yazıları ilə qarşılıqlı kilidlənməni önləyir.
        await access.LockCustomerAsync(token);
        await restaurants.AcquireScheduleLockAsync(snapshot.RestaurantId, token);
        await tables.AcquireReservationLockAsync(snapshot.RestaurantId, snapshot.TableId, token);
        var reservation = await LoadAsync(reservationId, null, token);
        if (reservation.TableId != snapshot.TableId || reservation.RestaurantId != snapshot.RestaurantId)
            throw new BusinessRuleException(ErrorCode.PreselectionRevisionConflict);
        var current = await LatestAsync(reservationId, token);
        var previousRequest = await revisions.Query(row => row.ReservationId == reservationId && row.RequestId == request.RequestId).SingleOrDefaultAsync(token);
        if (previousRequest is not null)
        {
            if (previousRequest.RequestHash != hash) throw new BusinessRuleException(ErrorCode.PreselectionRequestConflict);
            var replay = new ReservationSelectionSaveResponse(request.RequestId, previousRequest.Revision,
                await MapAsync(reservation, current, false, token));
            await transaction.CommitAsync(token);
            return replay;
        }
        if (current is null || current.Revision != request.ExpectedRevision)
            throw new BusinessRuleException(ErrorCode.PreselectionRevisionConflict);
        if (!ReservationSelectionRequestPolicy.IsEditable(reservation, clock.GetUtcNow().UtcDateTime) ||
            !await access.RestaurantAvailableAsync(reservation.RestaurantId, token))
            throw new BusinessRuleException(ErrorCode.PreselectionReadOnly);
        await packageAccess.RequireOrdersAsync(reservation.RestaurantId, token);
        var enabled = await restaurants.GetReservationPreselectionEnabledAsync(reservation.RestaurantId, token) == true;
        if (!enabled || !ReservationPreselectionPolicy.Ready)
            ReservationSelectionRequestPolicy.EnsureReduction(current.Lines.ToArray(), desired);
        var next = await BuildRevisionAsync(reservation, current, desired, request.RequestId, hash, current.Revision + 1, token);
        await revisions.Add(next);
        try { await revisions.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" })
        { throw new BusinessRuleException(ErrorCode.PreselectionRevisionConflict); }
        var result = new ReservationSelectionSaveResponse(request.RequestId, next.Revision, await MapAsync(reservation, next, false, token));
        await transaction.CommitAsync(token);
        return result;
    }

    public async Task<Domain.Entities.Reservation?> FindCreationAsync(int restaurantId, CreateReservationRequest request, CancellationToken token)
    {
        if (request.PreselectionItems is not { Count: > 0 } && request.PreselectionRequestId is null) return null;
        var actor = await access.RequireAsync(null, token);
        if (request.PreselectionRequestId is null || request.PreselectionRequestId == Guid.Empty)
            throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        var hash = ReservationSelectionRequestPolicy.CreationFingerprint(request);
        var match = await reservations.Query(row => row.RestaurantId == restaurantId && row.CustomerUserId == actor &&
            row.PreselectionRequestId == request.PreselectionRequestId)
            .Select(row => new { row.Id, row.PreselectionRequestHash }).SingleOrDefaultAsync(token);
        if (match is null)
        {
            if (request.PreselectionItems is not { Count: > 0 })
                throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
            return null;
        }
        if (match.PreselectionRequestHash != hash)
            throw new BusinessRuleException(ErrorCode.PreselectionRequestConflict);
        var reservation = await reservations.GetByIdForCustomerAsync(match.Id, actor, token)
            ?? throw new NotFoundException(ErrorCode.ReservationNotFound);
        if (reservation.RestaurantId != restaurantId) throw new NotFoundException(ErrorCode.ReservationNotFound);
        var latest = await LatestAsync(reservation.Id, token);
        reservation.SelectionRevisions = latest is null ? [] : [latest];
        await access.RequireAsync(null, token);
        return reservation;
    }

    public async Task<ReservationSelectionCreationResponse> GetCreationAsync(int restaurantId, Guid requestId, CancellationToken token)
    {
        if (restaurantId <= 0 || requestId == Guid.Empty) throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        var actor = await access.RequireAsync(null, token);
        var reservation = await reservations.Query(row => row.RestaurantId == restaurantId && row.CustomerUserId == actor &&
            row.PreselectionRequestId == requestId).Select(row => new { row.Id, Revision = row.SelectionRevisions.Max(v => (long?)v.Revision) ?? 0 })
            .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.PreselectionRequestNotFound);
        await access.RequireAsync(null, token);
        return new(reservation.Id, restaurantId, reservation.Revision, requestId);
    }

    public async Task AttachInitialAsync(Domain.Entities.Reservation reservation, CreateReservationRequest request, CancellationToken token)
    {
        if (request.PreselectionItems is not { Count: > 0 }) return;
        await access.RequireAsync(null, token);
        await packageAccess.RequireOrdersAsync(reservation.RestaurantId, token);
        ReservationPreselectionPolicy.EnsureCanCreateSelection(
            await restaurants.GetReservationPreselectionEnabledAsync(reservation.RestaurantId, token) == true);
        if (request.PreselectionRequestId is null || request.PreselectionRequestId == Guid.Empty)
            throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        reservation.PreselectionRequestId = request.PreselectionRequestId;
        reservation.PreselectionRequestHash = ReservationSelectionRequestPolicy.CreationFingerprint(request);
        reservation.SelectionRevisions.Add(await BuildRevisionAsync(reservation, null,
            ReservationSelectionRequestPolicy.Normalize(request.PreselectionItems), request.PreselectionRequestId.Value,
            reservation.PreselectionRequestHash, 1, token));
    }

    /// <summary>Aidiyyeti kilidden evvel/sonra eyni scalar snapshot ile oxuyur; tracked kohne statusla save etmir.</summary>
    private async Task<Domain.Entities.Reservation> LoadAsync(int reservationId, int? restaurantId, CancellationToken token)
    {
        if (reservationId <= 0 || restaurantId is <= 0) throw new BadRequestException(ErrorCode.PreselectionRequestInvalid);
        var actor = await access.RequireAsync(restaurantId, token);
        return await reservations.Query(row => row.Id == reservationId &&
            (restaurantId.HasValue ? row.RestaurantId == restaurantId : row.CustomerUserId == actor)).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ReservationNotFound);
    }

    /// <summary>Yalniz cari versiyanin setirlerini bir defe oxuyur; butun tarixceni her GET-e yuklemir.</summary>
    private Task<ReservationSelectionRevision?> LatestAsync(int reservationId, CancellationToken token)
        => revisions.Query(row => row.ReservationId == reservationId).OrderByDescending(row => row.Revision)
            .Include(row => row.Lines).FirstOrDefaultAsync(token);

    /// <summary>Tarixi seçimləri saxlayır; yazı hüququnu yalnız aid müştərinin faktiki paket və restoran imkanlarına görə göstərir.</summary>
    private async Task<ReservationSelectionResponse> MapAsync(Domain.Entities.Reservation reservation, ReservationSelectionRevision? revision,
        bool restaurantView, CancellationToken token)
    {
        var ids = revision?.Lines.Select(line => line.ItemId).ToArray() ?? [];
        var available = await AvailableMenu(reservation.RestaurantId).Where(row => ids.Contains(row.Id)).Select(row => row.Id).ToListAsync(token);
        var lines = revision?.Lines.OrderBy(line => line.ItemId).Select(line => new ReservationSelectionLineResponse(line.ItemId,
            line.Name, line.InitialUnitPrice, line.Quantity, line.Note, !available.Contains(line.ItemId),
            available.Contains(line.ItemId) ? line.InitialUnitPrice * line.Quantity : null)).ToArray() ?? [];
        var editable = !restaurantView && revision is not null && ReservationSelectionRequestPolicy.IsEditable(reservation, clock.GetUtcNow().UtcDateTime) &&
            await access.RestaurantAvailableAsync(reservation.RestaurantId, token);
        var allowsOrders = editable && await packageAccess.AllowsNewOrdersAsync(reservation.RestaurantId, token);
        var enabled = allowsOrders && ReservationPreselectionPolicy.Ready &&
            await restaurants.GetReservationPreselectionEnabledAsync(reservation.RestaurantId, token) == true;
        var (mode, reason) = (editable, allowsOrders, enabled) switch
        {
            (false, _, _) => ("readOnly", nameof(ErrorCode.PreselectionReadOnly)),
            (_, false, _) => ("readOnly", nameof(ErrorCode.PackageModuleUnavailable)),
            (_, _, false) => ("reduceOnly", nameof(ErrorCode.PreselectionDisabled)),
            _ => ("edit", null)
        };
        return new(reservation.Id, reservation.RestaurantId, revision?.Revision ?? 0, ReservationSelectionRequestPolicy.IsActive(reservation),
            mode, reason, true, enabled,
            false, ReservationSelectionRequestPolicy.MaxNoteLength,
            lines, lines.Sum(line => line.LineAmount ?? 0), revision?.ChangedAt);
    }

    /// <summary>Adi sifarisin mehsul/filial/kateqoriya statusu qaydasini saxlayir; stok ayirmir ve qiymet ved etmir.</summary>
    private IQueryable<Domain.Entities.Item> AvailableMenu(int restaurantId)
        => menu.Query(row => row.RestaurantId == restaurantId && row.IsActive && row.IsAvailable && row.Category.IsActive &&
            row.Category.RestaurantId == restaurantId && (row.StatusId == ECafe.Domain.Enums.StatusIds.Item(ECafe.Domain.Enums.ItemStatus.Available) ||
            row.StatusId == ECafe.Domain.Enums.StatusIds.Item(ECafe.Domain.Enums.ItemStatus.Limited)));

    /// <summary>Yeni mehsula ilkin ad/qiymet snapshot-u yaradir; movcud mehsulun snapshotunu ve excluded tarixcesini qorumus qalir.</summary>
    private async Task<ReservationSelectionRevision> BuildRevisionAsync(Domain.Entities.Reservation reservation, ReservationSelectionRevision? previous,
        IReadOnlyList<ReservationPreselectionItemRequest> desired, Guid requestId, string hash, long number, CancellationToken token)
    {
        var ids = desired.Select(line => line.ItemId).ToArray();
        var products = await AvailableMenu(reservation.RestaurantId).Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, token);
        var baseline = previous?.Lines.ToDictionary(row => row.ItemId) ?? [];
        var result = new ReservationSelectionRevision { ReservationId = reservation.Id,
            Revision = number, RequestId = requestId, RequestHash = hash, ActorUserId = reservation.CustomerUserId,
            ChangedAt = clock.GetUtcNow().UtcDateTime };
        foreach (var line in desired)
        {
            baseline.TryGetValue(line.ItemId, out var old);
            products.TryGetValue(line.ItemId, out var product);
            if (product is null && (old is null || line.Quantity != old.Quantity || line.Note != old.Note))
                throw new BusinessRuleException(ErrorCode.PreselectionItemUnavailable);
            var price = old?.InitialUnitPrice ?? product!.BasePrice;
            var name = old?.Name ?? product!.Name;
            if (string.IsNullOrWhiteSpace(name) || name.Length > 150 || price < 0 || price > 99999999.99m || decimal.Round(price, 2) != price)
                throw new BusinessRuleException(ErrorCode.PreselectionItemUnavailable);
            result.Lines.Add(new() { ItemId = line.ItemId, Name = name,
                InitialUnitPrice = price, Quantity = line.Quantity, Note = line.Note });
        }
        return result;
    }
}
