using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.RestaurantReviews;

public sealed partial class RestaurantReviewManager
{
    public async Task<PublicReviewPage> PublicPageAsync(int restaurantId, int? beforeId, CancellationToken token)
    {
        ValidateCursor(beforeId);
        await using var transaction = await transactions.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        await access.RequirePublicAsync(restaurantId, token);
        var rows = await PublicProjection(reviews.Query(row => row.RestaurantId == restaurantId).Visible()
            .Where(row => beforeId == null || row.Id < beforeId).OrderByDescending(row => row.Id).Take(RestaurantReviewPolicy.PageSize + 1)).ToListAsync(token);
        var totals = await summary.GetAsync([restaurantId], token);
        await transaction.CommitAsync(token);
        return new(totals.GetValueOrDefault(restaurantId, ReviewSummary.Empty), rows.Take(RestaurantReviewPolicy.PageSize).ToList(),
            rows.Count > RestaurantReviewPolicy.PageSize ? rows[RestaurantReviewPolicy.PageSize - 1].Id : null);
    }

    public async Task<ReviewCustomerContext> CustomerAsync(int restaurantId, int? beforeVisitId, CancellationToken token)
    {
        ValidateCursor(beforeVisitId);
        if (restaurantId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var actor = await access.RequireAsync(RestaurantReviewAccess.Customer, restaurantId, token);
        var canInteract = await access.CanInteractAsync(restaurantId, token);
        var eligible = sessions.Query().Where(RestaurantReviewPolicy.EligibleVisit).Select(row => row.Id);
        var page = await sessions.Query(row => row.RestaurantId == restaurantId && row.CustomerUserId == actor &&
                row.Table.RestaurantId == restaurantId && (beforeVisitId == null || row.Id < beforeVisitId))
            .OrderByDescending(row => row.Id).Take(RestaurantReviewPolicy.PageSize + 1)
            .Select(row => new { row.Id, row.OpenedAt, row.ClosedAt, row.StatusId, Eligible = eligible.Contains(row.Id) }).ToListAsync(token);
        var ids = page.Take(RestaurantReviewPolicy.PageSize).Select(row => row.Id).ToArray();
        var states = await visits.Query(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, token);
        var own = await reviews.Query(row => row.UserId == actor && row.RestaurantId == restaurantId && ids.Contains(row.TableSessionId ?? 0))
            .ToDictionaryAsync(row => row.TableSessionId!.Value, token);
        var result = page.Take(RestaurantReviewPolicy.PageSize).Select(session =>
        {
            var code = session.ClosedAt == null || session.StatusId != ECafe.Domain.Enums.StatusIds.TableSession(ECafe.Domain.Enums.TableSessionStatus.Closed)
                ? "AccountOpen" : session.Eligible ? "Eligible" : "ServiceNotReceived";
            var state = states.GetValueOrDefault(session.Id);
            var review = own.GetValueOrDefault(session.Id);
            return new ReviewVisitView(session.Id, Offset(session.OpenedAt), session.ClosedAt.HasValue ? Offset(session.ClosedAt.Value) : null,
                review is not null ? "AlreadyReviewed" : code, canInteract && code == "Eligible" && review is null,
                state?.Version ?? 0, state?.IsRestricted ?? false, review is null ? null : new OwnReview(review.Id, review.Rating, review.Comment,
                    Offset(review.CreatedAt), review.UpdatedAt.HasValue ? Offset(review.UpdatedAt.Value) : null,
                    state?.IsRestricted == true ? "AwaitingAdminReview" : "Published"));
        }).ToList();
        if (actor != await access.RequireAsync(RestaurantReviewAccess.Customer, restaurantId, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return new(canInteract, RestaurantReviewPolicy.MaxCommentLength, new(result,
            page.Count > RestaurantReviewPolicy.PageSize ? page[RestaurantReviewPolicy.PageSize - 1].Id : null));
    }

    public async Task<IReadOnlyList<ReviewReactionView>> ReactionsAsync(int restaurantId, int[] reviewIds, CancellationToken token)
    {
        var actor = await access.RequireAsync(RestaurantReviewAccess.Reaction, restaurantId, token);
        await access.RequirePublicAsync(restaurantId, token);
        if (reviewIds is null || reviewIds.Length > RestaurantReviewPolicy.PageSize || reviewIds.Any(id => id <= 0))
            throw new BadRequestException(ErrorCode.ReviewInvalid);
        var member = await access.IsRestaurantMemberAsync(actor, restaurantId, token);
        var result = await reviews.Query(row => row.RestaurantId == restaurantId && reviewIds.Contains(row.Id)).Visible()
            .Select(row => new ReviewReactionView(row.Id, row.Reactions.Any(value => value.UserId == actor && value.IsLiked),
                row.Reactions.Where(value => value.UserId == actor).Select(value => value.Version).FirstOrDefault(),
                row.Reactions.Count(value => value.IsLiked), row.UserId == actor, !member && row.UserId != actor)).ToListAsync(token);
        if (actor != await access.RequireAsync(RestaurantReviewAccess.Reaction, restaurantId, token))
            throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return result;
    }

    public async Task<ReviewPage<ManagerReviewView>> ManagerAsync(int restaurantId, int? beforeId, CancellationToken token)
    {
        ValidateCursor(beforeId);
        var actor = await access.RequireAsync(RestaurantReviewAccess.Manager, restaurantId, token);
        var query = reviews.Query(row => row.RestaurantId == restaurantId && (beforeId == null || row.Id < beforeId)).Visible()
            .OrderByDescending(row => row.Id).Take(RestaurantReviewPolicy.PageSize + 1);
        var rows = await PublicProjection(query).ToListAsync(token);
        var ids = rows.Take(RestaurantReviewPolicy.PageSize).Select(row => row.Id).ToArray();
        var versions = await replies.Query(row => ids.Contains(row.ReviewId)).ToDictionaryAsync(row => row.ReviewId, token);
        await access.RequireAsync(RestaurantReviewAccess.Manager, restaurantId, token);
        return new(rows.Take(RestaurantReviewPolicy.PageSize).Select(row =>
        {
            var reply = versions.GetValueOrDefault(row.Id);
            return new ManagerReviewView(row, reply?.Version ?? 0, reply?.Body is null || reply.ChangedByUserId == actor);
        }).ToList(),
            rows.Count > RestaurantReviewPolicy.PageSize ? rows[RestaurantReviewPolicy.PageSize - 1].Id : null);
    }

    public async Task<ReviewPage<ModerationReviewView>> AdminAsync(int? restaurantId, int? beforeVisitId, CancellationToken token)
    {
        ValidateCursor(beforeVisitId);
        if (restaurantId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        await access.RequireAsync(RestaurantReviewAccess.Admin, 0, token);
        var page = await visits.Query(row => (restaurantId == null || row.Session.RestaurantId == restaurantId) &&
                (beforeVisitId == null || row.Id < beforeVisitId)).OrderByDescending(row => row.Id).Take(RestaurantReviewPolicy.PageSize + 1)
            .Select(row => new { row.Id, row.Session.RestaurantId, row.Version, row.IsRestricted }).ToListAsync(token);
        var ids = page.Take(RestaurantReviewPolicy.PageSize).Select(row => row.Id).ToArray();
        var latest = await reviews.Query().IgnoreQueryFilters().Where(row => ids.Contains(row.TableSessionId ?? 0))
            .GroupBy(row => row.TableSessionId).Select(group => group.Max(row => row.Id)).ToArrayAsync(token);
        var rows = await PublicProjection(reviews.Query().IgnoreQueryFilters().Where(row => latest.Contains(row.Id))).ToDictionaryAsync(row => row.Id, token);
        var facts = await reviews.Query().IgnoreQueryFilters().Where(row => latest.Contains(row.Id))
            .Select(row => new { row.Id, row.TableSessionId, row.IsDeleted }).ToDictionaryAsync(row => row.TableSessionId!.Value, token);
        var counts = await reports.Query(row => ids.Contains(row.Review.TableSessionId ?? 0)).IgnoreQueryFilters().GroupBy(row => row.Review.TableSessionId)
            .Select(group => new { Id = group.Key!.Value, Count = group.Count() }).ToDictionaryAsync(row => row.Id, row => row.Count, token);
        await access.RequireAsync(RestaurantReviewAccess.Admin, 0, token);
        return new(page.Take(RestaurantReviewPolicy.PageSize).Select(row =>
        {
            var fact = facts.GetValueOrDefault(row.Id);
            return new ModerationReviewView(row.Id, row.RestaurantId, row.Version, row.IsRestricted,
                fact?.IsDeleted ?? true, fact is null ? null : rows.GetValueOrDefault(fact.Id), counts.GetValueOrDefault(row.Id));
        }).ToList(), page.Count > RestaurantReviewPolicy.PageSize ? page[RestaurantReviewPolicy.PageSize - 1].Id : null);
    }

    public async Task<ReviewPage<ReviewReportView>> ReportsAsync(int visitId, int? beforeId, CancellationToken token)
    {
        ValidateCursor(beforeId);
        await RequireAdminVisitAsync(visitId, token);
        var rows = await reports.Query(row => row.Review.TableSessionId == visitId && (beforeId == null || row.Id < beforeId))
            .IgnoreQueryFilters().OrderByDescending(row => row.Id).Take(RestaurantReviewPolicy.PageSize + 1)
            .Select(row => new ReviewReportView(row.Id, row.ReviewId, row.ReportedByUserId, row.Reason, Offset(row.CreatedAt))).ToListAsync(token);
        return new(rows.Take(RestaurantReviewPolicy.PageSize).ToList(), rows.Count > RestaurantReviewPolicy.PageSize ? rows[RestaurantReviewPolicy.PageSize - 1].Id : null);
    }

    public async Task<ReviewHistoryPage> HistoryAsync(int visitId, long? beforeId, CancellationToken token)
    {
        if (beforeId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        await RequireAdminVisitAsync(visitId, token);
        var rows = await audits.Query(row => row.EntityName == ModerationEntity && row.EntityId == visitId && row.Action == ModerationAction &&
                (beforeId == null || row.Id < beforeId)).OrderByDescending(row => row.Id).Take(RestaurantReviewPolicy.PageSize + 1).ToListAsync(token);
        return new(rows.Take(RestaurantReviewPolicy.PageSize).Select(row =>
        {
            using var json = JsonDocument.Parse(row.Metadata!);
            return new ReviewModerationHistoryView(row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), json.RootElement.GetProperty("restricted").GetBoolean(),
                json.RootElement.GetProperty("reason").GetString()!, Offset(row.OccurredAt ?? row.CreatedAt), row.UserId ?? 0);
        }).ToList(), rows.Count > RestaurantReviewPolicy.PageSize ? rows[RestaurantReviewPolicy.PageSize - 1].Id.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
    }

    /// <summary>Admin report/history oxumasında da faktiki platforma rolunu və ziyarət mövcudluğunu yoxlayır.</summary>
    private async Task RequireAdminVisitAsync(int visitId, CancellationToken token)
    {
        await access.RequireAsync(RestaurantReviewAccess.Admin, 0, token);
        if (!await visits.Query(row => row.Id == visitId).AnyAsync(token)) throw new NotFoundException(ErrorCode.ReviewNotFound);
    }

    /// <summary>Public DTO-nu SQL projection ilə qurur; müəllifin yalnız adı çıxır, ürək sayından iştirakçı siyahısı yüklənmir.</summary>
    private static IQueryable<PublicReview> PublicProjection(IQueryable<Review> query)
        => query.Select(row => new PublicReview(row.Id, row.User.Name, row.Rating, row.Comment, Offset(row.CreatedAt),
            row.UpdatedAt.HasValue ? Offset(row.UpdatedAt.Value) : null, row.Reactions.Count(value => value.IsLiked),
            row.Reply != null && row.Reply.Body != null ? new ReviewReplyView(row.Reply.Body, Offset(row.Reply.ChangedAt), row.Reply.IsEdited) : null));
}
