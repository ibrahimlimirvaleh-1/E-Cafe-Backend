using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using AuditEntity = ECafe.Domain.Entities.AuditLog;

namespace ECafe.Application.Services.RestaurantReviews;

public sealed partial class RestaurantReviewManager(IBaseRepository<Review> reviews, IBaseRepository<ReviewVisitState> visits,
    IBaseRepository<ReviewReaction> reactions, IBaseRepository<ReviewReply> replies, IBaseRepository<ReviewReport> reports,
    IBaseRepository<ReviewOperation> operations, IBaseRepository<AuditEntity> audits, ITableSessionRepository sessions,
    IRestaurantRepository restaurants, IUserRefreshTokenRepository userSessions, IApplicationDbTransactionFactory transactions,
    RestaurantReviewAccess access, IRestaurantReviewSummary summary, TimeProvider clock) : IRestaurantReviewService
{
    private const string ModerationEntity = AuditEntityTypes.RestaurantReviewVisit;
    private const string ModerationAction = AuditActions.RestaurantReviewModerated;

    /// <summary>Hər yazını eyni istifadəçi/restoran kilidində seriallaşdırır; receipt replay heç bir biznes action-u yenidən tətbiq etmir.</summary>
    private async Task<ReviewOperationReceipt> MutateAsync(int restaurantId, Guid requestId, string kind, object body,
        string audience, Func<int, Task<Review>> apply, CancellationToken token, object? auditDetails = null)
    {
        var identity = await RequireMutationActorAsync(audience, restaurantId, token);
        var actor = identity.Id;
        if (restaurantId <= 0 || requestId == Guid.Empty) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { restaurantId, kind, body }))));
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await userSessions.AcquireUserLockAsync(actor);
        await restaurants.AcquireScheduleLockAsync(restaurantId, token);
        if (identity != await RequireMutationActorAsync(audience, restaurantId, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var existing = await operations.Query(row => row.UserId == actor && row.RequestId == requestId).SingleOrDefaultAsync(token);
        if (existing is not null)
        {
            if (existing.Fingerprint != hash) throw new BusinessRuleException(ErrorCode.ReviewRequestConflict);
            await transaction.CommitAsync(token);
            return Receipt(existing);
        }
        var review = await apply(actor);
        try
        {
            await reviews.SaveChangesAsync();
            var operation = new ReviewOperation { UserId = actor, RequestId = requestId, RestaurantId = restaurantId,
                TableSessionId = review.TableSessionId!.Value, ReviewId = review.Id, Kind = kind, Fingerprint = hash, AppliedAt = Now() };
            await operations.Add(operation);
            await audits.Add(new AuditEntity { UserId = actor, RestaurantId = restaurantId,
                ActorRoleId = identity.RoleId,
                Action = AuditAction(kind),
                EntityName = kind == "moderate" ? ModerationEntity : AuditEntityTypes.RestaurantReview,
                EntityId = kind == "moderate" ? review.TableSessionId!.Value : review.Id, OccurredAt = Now(),
                Metadata = JsonSerializer.Serialize(auditDetails ?? new { requestId, reviewId = review.Id, visitId = review.TableSessionId }) });
            await reviews.SaveChangesAsync();
            await transaction.CommitAsync(token);
            return Receipt(operation);
        }
        catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.ReviewChanged); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" } &&
            exception.Entries.Any(entry => entry.Entity is Review or ReviewVisitState or ReviewReaction or ReviewReply or ReviewReport or ReviewOperation))
        { throw new BusinessRuleException(ErrorCode.ReviewChanged); }
    }

    /// <summary>Bəyənməni hesabın təsdiqlənmiş qlobal rolu, digər yazıları mövcud əməliyyat rolu ilə auditə bağlayır.</summary>
    private async Task<(int Id, int RoleId)> RequireMutationActorAsync(string audience, int restaurantId, CancellationToken token)
    {
        if (audience == RestaurantReviewAccess.Reaction) return await access.RequireLiveActorAsync(token);
        var actor = await access.RequireAsync(audience, restaurantId, token);
        return (actor, (int)(audience switch
        {
            RestaurantReviewAccess.Admin => RoleCode.SuperAdmin,
            RestaurantReviewAccess.Manager => RoleCode.Manager,
            _ => RoleCode.Customer
        }));
    }

    public async Task<ReviewOperationReceipt> ByRequestAsync(int restaurantId, Guid requestId, string audience, CancellationToken token)
    {
        var actor = await access.RequireAsync(audience, restaurantId, token);
        if (requestId == Guid.Empty || restaurantId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var reactionOnly = audience == RestaurantReviewAccess.Reaction;
        var row = await operations.Query(value => value.UserId == actor && value.RestaurantId == restaurantId &&
                value.RequestId == requestId && (!reactionOnly || value.Kind == ReactionKind))
            .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReviewRequestNotFound);
        return Receipt(row);
    }

    /// <summary>Sadəcə əməliyyatın tətbiq faktını verir; sonrakı redaktə və moderasiya nəticəsini köhnə uğur kimi qaytarmır.</summary>
    private static ReviewOperationReceipt Receipt(ReviewOperation row)
        => new(row.RequestId, row.Kind, row.RestaurantId, row.TableSessionId, row.ReviewId, Offset(row.AppliedAt));

    /// <summary>Review əməliyyatını mövcud audit kataloqunun sabit, lokallaşdırılan action koduna bağlayır.</summary>
    private static string AuditAction(string kind) => kind switch
    {
        "create" => AuditActions.RestaurantReviewCreated, "edit" => AuditActions.RestaurantReviewEdited,
        "delete" => AuditActions.RestaurantReviewDeleted, ReactionKind => AuditActions.RestaurantReviewReactionChanged,
        "reply" => AuditActions.RestaurantReviewReplyChanged, "deleteReply" => AuditActions.RestaurantReviewReplyDeleted,
        "report" => AuditActions.RestaurantReviewReported, "moderate" => AuditActions.RestaurantReviewModerated,
        _ => throw new InvalidOperationException("Unknown review action.")
    };

    /// <summary>Müəllifin ziyarətini tapır; başqa müştəri və restoran üçün mövcudluğu açıqlamır.</summary>
    private async Task<Review> OwnAsync(int restaurantId, int reviewId, int actor, CancellationToken token)
        => await reviews.QueryTracked(row => row.Id == reviewId && row.RestaurantId == restaurantId && row.UserId == actor &&
            row.TableSessionId != null && row.VisitState!.Session.CustomerUserId == actor)
            .Include(row => row.VisitState).SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReviewNotFound);

    /// <summary>Gizli, silinmiş və ya başqa restorana aid rəyi manager/reaksiya endpoint-lərində eyni 404 ilə qoruyur.</summary>
    private async Task<Review> VisibleAsync(int restaurantId, int reviewId, CancellationToken token)
        => await reviews.QueryTracked(row => row.Id == reviewId && row.RestaurantId == restaurantId).Visible()
            .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReviewNotFound);

    /// <summary>Versiya konflikti səssiz overwrite olmur; overflow üçün yeni rəqəm uydurulmur.</summary>
    private static void EnsureVersion(int current, int expected)
    {
        if (expected < 0 || current == int.MaxValue) throw new BadRequestException(ErrorCode.ReviewInvalid);
        if (current != expected) throw new BusinessRuleException(ErrorCode.ReviewChanged);
    }

    /// <summary>DB-in DateTime.Kind fərqindən asılı olmadan açıq UTC timestamp qaytarır.</summary>
    private static DateTimeOffset Offset(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    /// <summary>Server vaxtını PostgreSQL mikrosaniyəsinə normallaşdırır ki, ilk cavab və receipt lookup eyni tətbiq vaxtını qaytarsın.</summary>
    private DateTime Now()
    {
        var value = clock.GetUtcNow().UtcDateTime;
        return new(value.Ticks - value.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }

    /// <summary>Kursoru qeyri-müsbət ID ilə səssiz boş səhifəyə çevirmir.</summary>
    private static void ValidateCursor(int? cursor)
    {
        if (cursor <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
    }
}
