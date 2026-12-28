using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.DTOs.VisitReviews;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using AuditEntity = ECafe.Domain.Entities.AuditLog;
using MenuItem = ECafe.Domain.Entities.Item;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Application.Services.VisitReviews;

public sealed partial class VisitFeedbackManager(IBaseRepository<VisitFeedbackTarget> targets, IBaseRepository<VisitFeedback> reviews,
    IBaseRepository<VisitFeedbackReaction> reactions, IBaseRepository<VisitFeedbackReport> reports,
    IBaseRepository<VisitFeedbackOperation> operations, IBaseRepository<AuditEntity> audits, ITableSessionRepository sessions,
    IBaseRepository<MenuItem> items, IBaseRepository<OrderItem> lines, IUserRefreshTokenRepository userSessions, IVisitFeedbackWriteLock writeLock,
    IApplicationDbTransactionFactory transactions, RestaurantReviewAccess access, TimeProvider clock)
{
    private const string Customer = RestaurantReviewAccess.Customer;
    private const string Manager = RestaurantReviewAccess.Manager;
    private const string Admin = RestaurantReviewAccess.Admin;
    private const int PageSize = RestaurantReviewPolicy.PageSize;
    private const string ModerationAction = "VisitFeedbackVisibilityChanged";
    private static readonly int ClosedSession = StatusIds.TableSession(TableSessionStatus.Closed);
    private static readonly int ServedOrder = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served);
    private static readonly int ClosedOrder = StatusIds.Build(StatusType.Order, (int)OrderStatus.Closed);

    public async Task<VisitFeedbackReceipt> ByRequestAsync(int restaurantId, Guid requestId, CancellationToken token)
    {
        ValidateRequest(restaurantId, requestId);
        var (userId, _) = await access.RequireLiveActorAsync(token);
        var receipt = await operations.Query(row => row.UserId == userId && row.RestaurantId == restaurantId && row.RequestId == requestId)
            .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReviewRequestNotFound);
        if (userId != await access.RequireAsync(receipt.Audience, restaurantId, token))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return Receipt(receipt);
    }

    /// <summary>Hesabın cari müştəriyə, düzgün restorana, masaya və varsa rezervasiyaya aid olduğunu hər oxunuşda yoxlayır.</summary>
    private IQueryable<TableSession> OwnedVisits(int restaurantId, int visitId, int actor)
        => sessions.Query(row => row.Id == visitId && row.RestaurantId == restaurantId && row.CustomerUserId == actor &&
            row.Table.RestaurantId == restaurantId && (!row.ReservationId.HasValue || (row.Reservation != null &&
                row.Reservation.RestaurantId == restaurantId && row.Reservation.CustomerUserId == actor)));

    /// <summary>Yalnız faktiki təqdim edilmiş sifarişdə qalan miqdarı və məhsulun restoran aidiyyətini uyğun hesabdan götürür.</summary>
    private IQueryable<OrderItem> ServedLines(IQueryable<TableSession> ownedVisits, int restaurantId, int actor)
    {
        var restaurantItems = items.Query().IgnoreQueryFilters().Where(item => item.RestaurantId == restaurantId).Select(item => item.Id);
        return lines.Query(line => !line.IsDeleted && !line.Order.IsDeleted && line.Order.ServedAt != null &&
            (line.Order.StatusId == ServedOrder || line.Order.StatusId == ClosedOrder) &&
            line.Quantity > line.CancelledQuantity && line.CancelledQuantity >= 0 && restaurantItems.Contains(line.ItemId) &&
            ownedVisits.Any(visit => visit.StatusId == ClosedSession && visit.ClosedAt != null &&
                visit.Id == line.Order.TableSessionId && visit.RestaurantId == line.Order.RestaurantId &&
                visit.TableId == line.Order.TableId && (line.Order.CustomerUserId == null || line.Order.CustomerUserId == actor) &&
                (line.Order.ReservationId == null || line.Order.ReservationId == visit.ReservationId)));
    }

    /// <summary>İctimai menyuda görünən məhsulları seçir; menecer üçün aktiv, amma menyuda göstərilməyən məhsullar da saxlanır.</summary>
    private IQueryable<int> VisibleItemIds(int restaurantId, bool includeUnavailableItems = false)
        => items.Query(row => row.RestaurantId == restaurantId && row.IsActive && row.Category.RestaurantId == restaurantId &&
            (includeUnavailableItems || row.IsAvailable) &&
            row.Category.IsActive && !row.Category.IsDeleted).Select(row => row.Id);

    /// <summary>Rəyləri moderasiya, restoran aidiyyəti və müvafiq menyu görünürlüyü əsasında süzür.</summary>
    private IQueryable<VisitFeedback> Visible(int restaurantId, bool includeUnavailableItems = false)
    {
        var visibleItems = VisibleItemIds(restaurantId, includeUnavailableItems);
        return reviews.Query(row => !row.IsDeleted && !row.Target.IsRestricted && row.Target.Visit.RestaurantId == restaurantId &&
            row.Target.Visit.CustomerUserId == row.UserId && !row.User.IsDeleted &&
            (row.Target.ItemId == null || visibleItems.Contains(row.Target.ItemId.Value)));
    }

    /// <summary>Əməliyyat niyyətini ayrıca restoran kilidində yoxlayır; yazı, receipt və audit eyni transaction-da saxlanır.</summary>
    private async Task<VisitFeedbackReceipt> MutateAsync(int restaurantId, Guid requestId, string audience, string kind, object body,
        Func<int, Task<VisitFeedback>> write, CancellationToken token, string? moderationReason = null)
    {
        ValidateRequest(restaurantId, requestId);
        var actor = await access.RequireAsync(audience, restaurantId, token);
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { restaurantId, audience, kind, body })));
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await userSessions.AcquireUserLockAsync(actor);
        await writeLock.AcquireAsync(restaurantId, token);
        if (actor != await access.RequireAsync(audience, restaurantId, token))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        var prior = await operations.Query(row => row.UserId == actor && row.RequestId == requestId).SingleOrDefaultAsync(token);
        if (prior is not null)
        {
            if (prior.Fingerprint != fingerprint) throw new BusinessRuleException(ErrorCode.ReviewRequestConflict);
            await transaction.CommitAsync(token);
            return Receipt(prior);
        }

        try
        {
            var row = await write(actor);
            token.ThrowIfCancellationRequested();
            await reviews.SaveChangesAsync();
            token.ThrowIfCancellationRequested();
            var operation = new VisitFeedbackOperation
            {
                UserId = actor, RequestId = requestId, RestaurantId = restaurantId, ReviewId = row.Id, TargetId = row.Target.Id,
                VisitId = row.Target.VisitId, ItemId = row.Target.ItemId, Audience = audience, Kind = kind,
                Fingerprint = fingerprint, AppliedAt = Now()
            };
            await operations.Add(operation);
            await audits.Add(new AuditEntity
            {
                UserId = actor, RestaurantId = restaurantId, ActorRoleId = (int)(audience switch
                {
                    Admin => RoleCode.SuperAdmin, Manager => RoleCode.Manager, _ => RoleCode.Customer
                }),
                Action = kind == "moderate" ? ModerationAction : "VisitFeedback:" + kind,
                EntityName = kind == "moderate" ? nameof(VisitFeedbackTarget) : nameof(VisitFeedback),
                EntityId = kind == "moderate" ? row.Target.Id : row.Id, OccurredAt = operation.AppliedAt,
                Metadata = JsonSerializer.Serialize(new { requestId, visitId = row.Target.VisitId, row.Target.ItemId,
                    reviewId = row.Id, restricted = kind == "moderate" ? (bool?)row.Target.IsRestricted : null, reason = moderationReason })
            });
            token.ThrowIfCancellationRequested();
            await reviews.SaveChangesAsync();
            await transaction.CommitAsync(token);
            return Receipt(operation);
        }
        catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.ReviewChanged); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" } &&
            exception.Entries.Any(entry => entry.Entity is VisitFeedback or VisitFeedbackTarget or VisitFeedbackReaction or VisitFeedbackOperation))
        { throw new BusinessRuleException(ErrorCode.ReviewChanged); }
    }

    /// <summary>Yazı niyyəti üçün etibarlı restoran və boş olmayan UUID tələb edir.</summary>
    private static void ValidateRequest(int restaurantId, Guid requestId)
    {
        if (restaurantId <= 0 || requestId == Guid.Empty) throw new BadRequestException(ErrorCode.ReviewInvalid);
    }

    /// <summary>Versiya dəyəri köhnədirsə əvvəlki yazını səssiz əvəz etmir.</summary>
    private static void CheckVersion(int current, int expected)
    {
        if (expected < 0 || current == int.MaxValue) throw new BadRequestException(ErrorCode.ReviewInvalid);
        if (current != expected) throw new BusinessRuleException(ErrorCode.ReviewChanged);
    }

    /// <summary>Rəy üçün yalnız təsdiqlənmiş 1–5 diapazonunu yoxlayır, əlavə onluq addımı tətbiq etmir.</summary>
    private static string RatingKey(decimal rating)
        => rating is >= 1m and <= 5m ? rating.ToString("G29", CultureInfo.InvariantCulture)
            : throw new BusinessRuleException(ErrorCode.ReviewInvalid);

    /// <summary>Əməliyyatın tətbiq edilməsini qaytarır; receipt cari rəy məzmunu deyil.</summary>
    private static VisitFeedbackReceipt Receipt(VisitFeedbackOperation value)
        => new(value.RequestId, value.Kind, value.RestaurantId, value.VisitId, value.ItemId, value.ReviewId, value.TargetId, Offset(value.AppliedAt));

    /// <summary>İlk cavab və sonrakı receipt oxunuşu üçün PostgreSQL vaxt dəqiqliyini istifadə edir.</summary>
    private DateTime Now()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }

    /// <summary>Tarixləri DB materializasiyasından asılı olmayaraq açıq UTC kimi ötürür.</summary>
    private static DateTimeOffset Offset(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    /// <summary>Qeyri-müsbət cursor-u səssiz boş səhifəyə çevirmir.</summary>
    private static void ValidateCursor(int? id)
    {
        if (id <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
    }
}
