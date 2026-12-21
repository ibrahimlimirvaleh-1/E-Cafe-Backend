using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Repositories.Feedback;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repository;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed partial class CustomerFeedbackManager(IFeedbackRepository threads, IBaseRepository<FeedbackEntry> entries,
    IBaseRepository<FeedbackRead> reads, IBaseRepository<FeedbackOperation> operations, IBaseRepository<Domain.Entities.AuditLog> audits,
    IBaseRepository<Domain.Entities.Reservation> reservations, IBaseRepository<Order> orders, IRestaurantRepository restaurants,
    IApplicationDbTransactionFactory transactions, CustomerFeedbackAccess access,
    CustomerFeedbackMedia media, CustomerFeedbackNotifications notifications, INotificationChangeDispatcher dispatcher,
    TimeProvider clock) : ICustomerFeedbackService
{
    /// <summary>UUID-ni canlı actor/scope və canonical body-yə bağlayır; receipt replay status/history/notification yaratmır.</summary>
    private async Task<FeedbackOperationReceipt> MutateAsync(FeedbackScope scope, int? id, Guid requestId, string kind, object body,
        Func<int, FeedbackThread?, Task<FeedbackEntry>> apply, CancellationToken token)
    {
        var actor = await access.RequireAsync(scope, token);
        if (requestId == Guid.Empty || id is <= 0 || scope.Audience == CustomerFeedbackPolicy.Oversight)
            throw new BadRequestException(ErrorCode.FeedbackInvalid);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            { scope.Audience, scope.RestaurantId, id, kind, body }))));
        FeedbackOperationReceipt result;
        try
        {
            await using (var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token))
            {
                await threads.LockActorAsync(actor, token);
                if (id.HasValue) await threads.LockAsync(id.Value, token);
                await access.RequireAsync(scope, token);
                var existing = await operations.Query(row => row.UserId == actor && row.RequestId == requestId).SingleOrDefaultAsync(token);
                if (existing != null)
                {
                    if (existing.Fingerprint != fingerprint) throw new BusinessRuleException(ErrorCode.FeedbackRequestConflict);
                    await RequireThreadAsync(scope, existing.ThreadId, actor, false, token);
                    await transaction.CommitAsync(token);
                    return Receipt(existing);
                }
                var thread = id.HasValue ? await RequireThreadAsync(scope, id.Value, actor, true, token) : null;
                var entry = await apply(actor, thread);
                await access.RequireAsync(scope, token);
                await entries.Add(entry);
                await entries.SaveChangesAsync();
                var operation = new FeedbackOperation { UserId = actor, RequestId = requestId, Scope = scope.Audience,
                    ScopeRestaurantId = scope.RestaurantId, Kind = kind, Fingerprint = fingerprint, ThreadId = entry.Thread.Id,
                    EntryId = entry.Id, Version = entry.Thread.Version, AppliedAtUtc = Now() };
                await operations.Add(operation);
                await audits.Add(new Domain.Entities.AuditLog { UserId = actor, RestaurantId = entry.Thread.RestaurantId,
                    ActorRoleId = scope.Audience == CustomerFeedbackPolicy.Customer ? 5 : scope.Audience == CustomerFeedbackPolicy.Manager ? 3 : 1,
                    Action = kind switch { "create" => AuditActions.FeedbackCreated, "message" => AuditActions.FeedbackMessageAdded,
                        "resolve" => AuditActions.FeedbackResolved, "reopen" => AuditActions.FeedbackReopened, _ => throw Invalid() },
                    EntityName = AuditEntityTypes.FeedbackThread, EntityId = entry.Thread.Id,
                    OccurredAt = Now(), Metadata = JsonSerializer.Serialize(new { requestId, kind, version = entry.Thread.Version }) });
                await notifications.AddAsync(entry.Thread, entry, kind, token);
                await entries.SaveChangesAsync();
                await access.RequireAsync(scope, token);
                await transaction.CommitAsync(token);
                result = Receipt(operation);
            }
        }
        catch (DbUpdateConcurrencyException) { dispatcher.Discard(); throw new BusinessRuleException(ErrorCode.FeedbackChanged); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" } &&
            exception.Entries.Any(value => value.Entity is FeedbackThread or FeedbackEntry or FeedbackRead or FeedbackOperation))
        { dispatcher.Discard(); throw new BusinessRuleException(ErrorCode.FeedbackChanged); }
        catch { dispatcher.Discard(); throw; }
        await dispatcher.FlushAsync(token);
        return result;
    }

    public async Task<FeedbackOperationReceipt> ByRequestAsync(FeedbackScope scope, Guid requestId, CancellationToken token)
    {
        var actor = await access.RequireAsync(scope, token);
        if (requestId == Guid.Empty || scope.Audience == CustomerFeedbackPolicy.Oversight) throw Invalid();
        await using var transaction = await transactions.BeginTransactionAsync(token);
        await threads.LockActorAsync(actor, token);
        await access.RequireAsync(scope, token);
        var row = await operations.Query(value => value.UserId == actor && value.RequestId == requestId &&
            value.Scope == scope.Audience && value.ScopeRestaurantId == scope.RestaurantId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.FeedbackRequestNotFound);
        await RequireThreadAsync(scope, row.ThreadId, actor, false, token);
        await transaction.CommitAsync(token);
        return Receipt(row);
    }

    /// <summary>Yalnız receipt-in tarixi tətbiq faktını verir; cari söhbət vəziyyəti ayrıca GET ilə alınır.</summary>
    private static FeedbackOperationReceipt Receipt(FeedbackOperation row)
        => new(row.RequestId, row.Kind, row.Scope, row.ScopeRestaurantId, row.ThreadId, row.EntryId, row.Version, Offset(row.AppliedAtUtc));

    /// <summary>Müştəri yalnız öz, menecer yalnız cari restoran, admin isə seçilmiş support/oversight təyinatını oxuyur.</summary>
    private IQueryable<FeedbackThread> Scoped(FeedbackScope scope, int actor, bool tracked = false)
    {
        var query = tracked ? threads.QueryTracked() : threads.Query();
        return scope.Audience switch
        {
            CustomerFeedbackPolicy.Customer => query.Where(row => row.CustomerUserId == actor),
            CustomerFeedbackPolicy.Manager => query.Where(row => row.Destination == CustomerFeedbackPolicy.Restaurant && row.RestaurantId == scope.RestaurantId),
            CustomerFeedbackPolicy.Support => query.Where(row => row.Destination == CustomerFeedbackPolicy.Support),
            CustomerFeedbackPolicy.Oversight => query.Where(row => row.Destination == CustomerFeedbackPolicy.Restaurant &&
                (!scope.RestaurantId.HasValue || row.RestaurantId == scope.RestaurantId)),
            _ => throw new ForbiddenException(ErrorCode.AccessDenied)
        };
    }

    /// <summary>Foreign obyektin mövcudluğunu sızdırmadan eyni access projection-u tracked və readonly oxumaya tətbiq edir.</summary>
    private async Task<FeedbackThread> RequireThreadAsync(FeedbackScope scope, int id, int actor, bool tracked, CancellationToken token)
    {
        if (id <= 0) throw Invalid();
        return await Scoped(scope, actor, tracked).Include(row => row.Restaurant).SingleOrDefaultAsync(row => row.Id == id, token)
            ?? throw new NotFoundException(ErrorCode.FeedbackNotFound);
    }

    /// <summary>Söhbət versiyasının köhnə nüsxəsini və sayğac overflow-unu səssiz tətbiq etmir.</summary>
    private static void Version(FeedbackThread row, int expected)
    {
        if (expected <= 0 || row.Version == int.MaxValue || row.LastSequence == int.MaxValue) throw Invalid();
        if (row.Version != expected) throw new BusinessRuleException(ErrorCode.FeedbackChanged);
    }

    /// <summary>Server vaxtını PostgreSQL mikrosaniyəsinə uyğun saxlayaraq ilk cavabla readback-i eyniləşdirir.</summary>
    private DateTime Now()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }

    /// <summary>DB tarixini açıq UTC offset ilə qaytarır.</summary>
    private static DateTimeOffset Offset(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    /// <summary>Yanlış giriş üçün məxfi məzmunu xəta mesajına daşımayan mərkəzi kod verir.</summary>
    private static BadRequestException Invalid() => new(ErrorCode.FeedbackInvalid);
}
