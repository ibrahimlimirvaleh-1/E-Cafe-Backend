using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed partial class CustomerFeedbackManager
{
    public Task<FeedbackOperationReceipt> CreateAsync(FeedbackCreateRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = CustomerFeedbackPolicy.Text(request.Body);
        return MutateAsync(new(CustomerFeedbackPolicy.Customer), null, request.RequestId, "create", request with { Body = body }, async (actor, _) =>
        {
            if (request.Destination is not CustomerFeedbackPolicy.Restaurant and not CustomerFeedbackPolicy.Support ||
                request.Destination == CustomerFeedbackPolicy.Restaurant && request.RestaurantId is not > 0 ||
                request.Destination == CustomerFeedbackPolicy.Support && request.RestaurantId != null || request.ImageFileId is <= 0)
                throw Invalid();
            if (request.RestaurantId.HasValue && !await EligibleRestaurants().AnyAsync(row => row.Id == request.RestaurantId, token)) throw Invalid();
            await ValidateRecordAsync(actor, request.RecordKind, request.RecordId, request.RestaurantId, token);
            if (request.ImageFileId.HasValue) await media.ValidateAsync(request.ImageFileId.Value, actor, token);
            var row = new FeedbackThread { CustomerUserId = actor, Destination = request.Destination, RestaurantId = request.RestaurantId,
                ReservationId = request.RecordKind == "reservation" ? request.RecordId : null,
                OrderId = request.RecordKind == "order" ? request.RecordId : null, CreatedAtUtc = Now(), UpdatedAtUtc = Now() };
            await threads.Add(row);
            return Entry(row, actor, CustomerFeedbackPolicy.Customer, "message", body, request.ImageFileId);
        }, token);
    }

    public Task<FeedbackOperationReceipt> MessageAsync(FeedbackScope scope, int id, FeedbackMessageRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireWriter(scope);
        var body = CustomerFeedbackPolicy.Text(request.Body);
        return MutateAsync(scope, id, request.RequestId, "message", new { request.ExpectedVersion, Body = body, request.ImageFileId }, async (actor, thread) =>
        {
            Version(thread!, request.ExpectedVersion);
            if (thread!.Status == CustomerFeedbackPolicy.Resolved) throw new BusinessRuleException(ErrorCode.FeedbackResolved);
            if (request.ImageFileId.HasValue) await media.ValidateAsync(request.ImageFileId.Value, actor, token);
            thread.Version++;
            if (scope.Audience != CustomerFeedbackPolicy.Customer) thread.Status = CustomerFeedbackPolicy.Active;
            return Entry(thread, actor, scope.Audience, "message", body, request.ImageFileId);
        }, token);
    }

    public Task<FeedbackOperationReceipt> ResolveAsync(FeedbackScope scope, int id, FeedbackDecisionRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (scope.Audience is not CustomerFeedbackPolicy.Manager and not CustomerFeedbackPolicy.Support)
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var reason = CustomerFeedbackPolicy.Text(request.Reason);
        return MutateAsync(scope, id, request.RequestId, "resolve", new { request.ExpectedVersion, Reason = reason }, (actor, thread) =>
        {
            Version(thread!, request.ExpectedVersion);
            if (thread!.Status == CustomerFeedbackPolicy.Resolved) throw new BusinessRuleException(ErrorCode.FeedbackChanged);
            thread.Status = CustomerFeedbackPolicy.Resolved;
            thread.Version++;
            return Task.FromResult(Entry(thread, actor, scope.Audience, "resolution", reason, null));
        }, token);
    }

    public Task<FeedbackOperationReceipt> ReopenAsync(int id, FeedbackDecisionRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = CustomerFeedbackPolicy.Text(request.Reason);
        return MutateAsync(new(CustomerFeedbackPolicy.Customer), id, request.RequestId, "reopen", new { request.ExpectedVersion, Reason = reason }, (actor, thread) =>
        {
            Version(thread!, request.ExpectedVersion);
            if (thread!.Status != CustomerFeedbackPolicy.Resolved) throw new BusinessRuleException(ErrorCode.FeedbackChanged);
            thread.Status = CustomerFeedbackPolicy.Active;
            thread.Version++;
            return Task.FromResult(Entry(thread, actor, CustomerFeedbackPolicy.Customer, "reopen", reason, null));
        }, token);
    }

    public async Task MarkReadAsync(FeedbackScope scope, int id, FeedbackReadRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (scope.Audience == CustomerFeedbackPolicy.Oversight) throw new ForbiddenException(ErrorCode.AccessDenied);
        var actor = await access.RequireAsync(scope, token);
        await using var transaction = await transactions.BeginTransactionAsync(token);
        await threads.LockActorAsync(actor, token);
        await threads.LockAsync(id, token);
        await access.RequireAsync(scope, token);
        var thread = await RequireThreadAsync(scope, id, actor, false, token);
        if (request.UpToSequence < 0 || request.UpToSequence > thread.LastSequence) throw Invalid();
        var row = await reads.QueryTracked(value => value.ThreadId == id && value.UserId == actor && value.Audience == scope.Audience).SingleOrDefaultAsync(token);
        if (row is null)
        {
            row = new FeedbackRead { ThreadId = id, UserId = actor, Audience = scope.Audience };
            await reads.Add(row);
        }
        row.LastReadSequence = Math.Max(row.LastReadSequence, request.UpToSequence);
        row.ReadAtUtc = Now();
        await reads.SaveChangesAsync();
        await access.RequireAsync(scope, token);
        await transaction.CommitAsync(token);
    }

    /// <summary>Mesaj və qərarları eyni dəyişməz sequence tarixçəsinə əlavə edir; saxlanmış köhnə entry dəyişmir.</summary>
    private FeedbackEntry Entry(FeedbackThread row, int actor, string author, string kind, string body, int? image)
    {
        if (row.LastSequence == int.MaxValue) throw Invalid();
        row.LastSequence++;
        row.UpdatedAtUtc = Now();
        return new FeedbackEntry { Thread = row, Sequence = row.LastSequence, Kind = kind, ActorUserId = actor,
            AuthorKind = author, Body = body, ImageFileId = image, CreatedAtUtc = Now() };
    }

    /// <summary>Yalnız müştəri və cavablandıran iki məsul tərəf mesaj yaza bilir; oversight bu helper-dən də keçmir.</summary>
    private static void RequireWriter(FeedbackScope scope)
    {
        if (scope.Audience is not CustomerFeedbackPolicy.Customer and not CustomerFeedbackPolicy.Manager and not CustomerFeedbackPolicy.Support)
            throw new ForbiddenException(ErrorCode.AccessDenied);
    }

    /// <summary>Əlaqəli qeydin canlı ownership və restoranını serverdən yoxlayır; sifariş/rezervasiyaya yazı etmir.</summary>
    private async Task ValidateRecordAsync(int actor, string? kind, int? id, int? restaurantId, CancellationToken token)
    {
        if (kind == null && id == null) return;
        if (id is not > 0 || kind is not "reservation" and not "order") throw Invalid();
        var exists = kind == "reservation"
            ? await reservations.Query(row => row.Id == id && row.CustomerUserId == actor &&
                (!restaurantId.HasValue || row.RestaurantId == restaurantId)).AnyAsync(token)
            : await OwnOrders(actor).Where(row => row.Id == id && (!restaurantId.HasValue || row.RestaurantId == restaurantId)).AnyAsync(token);
        if (!exists) throw new NotFoundException(ErrorCode.FeedbackNotFound);
    }

    /// <summary>Müştərinin öz order ID-si və ya hesabına bağlı eyni restoran sessiyası üzrə adi sifarişlərini seçir.</summary>
    private IQueryable<Order> OwnOrders(int actor)
        => orders.Query(row => row.CustomerUserId == actor || row.TableSession != null &&
            row.TableSession.CustomerUserId == actor && row.TableSession.RestaurantId == row.RestaurantId &&
            (!row.ReservationId.HasValue || row.Reservation!.CustomerUserId == actor && row.Reservation.RestaurantId == row.RestaurantId));
}
