using System.Data;
using System.Globalization;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.DTOs.VisitReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.VisitReviews;

public sealed partial class VisitFeedbackManager
{
    public async Task<PublicReviewPage> PublicAsync(int restaurantId, int? itemId, int? beforeId, CancellationToken token)
    {
        ValidateCursor(beforeId);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        await access.RequirePublicAsync(restaurantId, token);
        if (itemId.HasValue && !await VisibleItemIds(restaurantId).AnyAsync(id => id == itemId, token))
            throw new NotFoundException(ErrorCode.ReviewNotFound);
        var query = Visible(restaurantId).Where(row => row.Target.ItemId == itemId);
        var stats = await query.GroupBy(_ => 1).Select(group => new { Count = group.Count(), Average = group.Average(row => row.Rating) })
            .SingleOrDefaultAsync(token);
        var page = await ProjectPublic(query.Where(row => beforeId == null || row.Id < beforeId)
            .OrderByDescending(row => row.Id).Take(PageSize + 1)).ToArrayAsync(token);
        await transaction.CommitAsync(token);
        var summary = stats is null ? ReviewSummary.Empty : new ReviewSummary(decimal.Round(stats.Average, 1, MidpointRounding.AwayFromZero), stats.Count);
        return new(summary, page.Take(PageSize).ToArray(), page.Length > PageSize ? page[PageSize - 1].Id : null);
    }

    public async Task<VisitFeedbackCustomerContext> CustomerAsync(int restaurantId, int visitId, int? beforeItemId, CancellationToken token)
    {
        ValidateCursor(beforeItemId);
        if (restaurantId <= 0 || visitId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var actor = await access.RequireAsync(Customer, restaurantId, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var owned = OwnedVisits(restaurantId, visitId, actor);
        var visit = await owned.Select(row => new { row.StatusId, row.ClosedAt }).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ReviewNotFound);
        var canInteract = await access.CanInteractAsync(restaurantId, token);
        var eligible = ServedLines(owned, restaurantId, actor);
        var hasService = await eligible.AnyAsync(token);
        var code = visit.StatusId != ClosedSession || visit.ClosedAt is null ? "AccountOpen" : hasService ? "Eligible" : "ServiceNotReceived";
        var foods = await eligible.Where(row => beforeItemId == null || row.ItemId < beforeItemId).GroupBy(row => row.ItemId)
            .Select(group => new
            {
                ItemId = group.Key,
                Name = group.OrderByDescending(row => row.Id).Select(row => row.NameSnapshot).First()
            }).OrderByDescending(row => row.ItemId).Take(PageSize + 1).ToArrayAsync(token);
        var ids = foods.Take(PageSize).Select(row => row.ItemId).ToArray();
        var stored = await targets.Query(row => row.VisitId == visitId && (row.ItemId == null || ids.Contains(row.ItemId.Value)))
            .Include(row => row.Reviews.Where(r => r.UserId == actor && !r.IsDeleted)).ToArrayAsync(token);
        var foodStates = stored.Where(row => row.ItemId.HasValue).ToDictionary(row => row.ItemId!.Value);
        var result = new VisitFeedbackCustomerContext(visitId, code,
            OwnOption(null, null, stored.SingleOrDefault(row => row.ItemId == null), hasService && canInteract),
            new(foods.Take(PageSize).Select(row => OwnOption(row.ItemId, row.Name, foodStates.GetValueOrDefault(row.ItemId), canInteract)).ToArray(),
                foods.Length > PageSize ? foods[PageSize - 1].ItemId : null));
        await transaction.CommitAsync(token);
        if (actor != await access.RequireAsync(Customer, restaurantId, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return result;
    }

    public async Task<IReadOnlyList<ReviewReactionView>> ReactionsAsync(int restaurantId, int[] reviewIds, CancellationToken token)
    {
        if (reviewIds.Length > PageSize || reviewIds.Any(id => id <= 0)) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var actor = await access.RequireAsync(Customer, restaurantId, token);
        await access.RequirePublicAsync(restaurantId, token);
        var feed = await Visible(restaurantId).Where(row => reviewIds.Contains(row.Id))
            .Select(row => new
            {
                row.Id, IsOwn = row.UserId == actor,
                Count = row.Reactions.Count(reaction => reaction.IsLiked),
                Own = row.Reactions.Where(reaction => reaction.UserId == actor).Select(reaction => new { reaction.IsLiked, reaction.Version }).FirstOrDefault()
            }).ToArrayAsync(token);
        if (actor != await access.RequireAsync(Customer, restaurantId, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return feed.Select(row => new ReviewReactionView(row.Id, row.Own?.IsLiked ?? false, row.Own?.Version ?? 0, row.Count, row.IsOwn, true)).ToArray();
    }

    public async Task<ReviewPage<VisitFeedbackManagementRow>> ManagementAsync(int restaurantId, string? kind, int? beforeId, CancellationToken token)
    {
        ValidateCursor(beforeId);
        var service = IsService(kind);
        var actor = await access.RequireAsync(Manager, restaurantId, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var query = Visible(restaurantId, includeUnavailableItems: true).Where(row => (service == null || (row.Target.ItemId == null) == service) &&
            (beforeId == null || row.Id < beforeId));
        var keys = await query.OrderByDescending(row => row.Id).Take(PageSize + 1)
            .Select(row => new { row.Id, row.Target.ItemId }).ToArrayAsync(token);
        var ids = keys.Take(PageSize).Select(row => row.Id).ToArray();
        var values = await ProjectPublic(query.Where(row => ids.Contains(row.Id))).ToDictionaryAsync(row => row.Id, token);
        await transaction.CommitAsync(token);
        if (actor != await access.RequireAsync(Manager, restaurantId, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return new(keys.Take(PageSize).Select(row => new VisitFeedbackManagementRow(row.ItemId, values[row.Id], values[row.Id].Reply is null)).ToArray(),
            keys.Length > PageSize ? keys[PageSize - 1].Id : null);
    }

    public async Task<ReviewPage<VisitFeedbackAdminRow>> AdminAsync(int? restaurantId, string? kind, int? beforeTargetId, CancellationToken token)
    {
        ValidateCursor(restaurantId);
        ValidateCursor(beforeTargetId);
        var service = IsService(kind);
        var actor = await access.RequireAsync(Admin, 0, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var keys = await targets.Query(row => (restaurantId == null || row.Visit.RestaurantId == restaurantId) &&
            (service == null || (row.ItemId == null) == service) && (beforeTargetId == null || row.Id < beforeTargetId))
            .OrderByDescending(row => row.Id).Take(PageSize + 1)
            .Select(row => new { row.Id, row.VisitId, row.ItemId, row.Visit.RestaurantId, row.Version, row.IsRestricted })
            .ToArrayAsync(token);
        var targetsOnPage = keys.Take(PageSize).Select(row => row.Id).ToArray();
        var latest = await reviews.Query().IgnoreQueryFilters().Where(row => targetsOnPage.Contains(row.TargetId))
            .GroupBy(row => row.TargetId).Select(group => group.OrderBy(row => row.IsDeleted).ThenByDescending(row => row.Id)
                .Select(row => new { row.Id, row.TargetId, row.IsDeleted }).First()).ToDictionaryAsync(row => row.TargetId, token);
        var reviewIds = latest.Values.Select(row => row.Id).ToArray();
        var view = await ProjectPublic(reviews.Query().IgnoreQueryFilters().Where(row => reviewIds.Contains(row.Id)))
            .ToDictionaryAsync(row => row.Id, token);
        var counts = await reports.Query().IgnoreQueryFilters().Where(row => targetsOnPage.Contains(row.Review.TargetId))
            .GroupBy(row => row.Review.TargetId).Select(group => new { TargetId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.TargetId, row => row.Count, token);
        await transaction.CommitAsync(token);
        if (actor != await access.RequireAsync(Admin, 0, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return new(keys.Take(PageSize).Select(row => new VisitFeedbackAdminRow(row.Id, row.RestaurantId, row.VisitId, row.ItemId,
            row.Version, row.IsRestricted, latest[row.Id].IsDeleted, view[latest[row.Id].Id], counts.GetValueOrDefault(row.Id))).ToArray(),
            keys.Length > PageSize ? keys[PageSize - 1].Id : null);
    }

    public async Task<ReviewPage<ReviewReportView>> ReportsAsync(int restaurantId, int targetId, int? beforeId, CancellationToken token)
    {
        ValidateCursor(beforeId);
        var actor = await RequireAdminTargetAsync(restaurantId, targetId, token);
        var page = await reports.Query().IgnoreQueryFilters().Where(row => row.Review.TargetId == targetId && (beforeId == null || row.Id < beforeId))
            .OrderByDescending(row => row.Id).Take(PageSize + 1)
            .Select(row => new ReviewReportView(row.Id, row.ReviewId, row.ReportedByUserId, row.Reason, Offset(row.CreatedAt))).ToArrayAsync(token);
        if (actor != await access.RequireAsync(Admin, 0, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return new(page.Take(PageSize).ToArray(), page.Length > PageSize ? page[PageSize - 1].Id : null);
    }

    public async Task<ReviewHistoryPage> HistoryAsync(int restaurantId, int targetId, long? beforeId, CancellationToken token)
    {
        if (beforeId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var actor = await RequireAdminTargetAsync(restaurantId, targetId, token);
        var page = await audits.Query(row => row.RestaurantId == restaurantId && row.EntityName == nameof(VisitFeedbackTarget)
            && row.EntityId == targetId && row.Action == ModerationAction && (beforeId == null || row.Id < beforeId))
            .OrderByDescending(row => row.Id).Take(PageSize + 1)
            .Select(row => new { row.Id, row.Metadata, row.OccurredAt, row.CreatedAt, row.UserId }).ToArrayAsync(token);
        if (actor != await access.RequireAsync(Admin, 0, token)) throw new UnauthorizedException(ErrorCode.SessionInvalid);
        return new(page.Take(PageSize).Select(row =>
        {
            using var metadata = JsonDocument.Parse(row.Metadata!);
            return new ReviewModerationHistoryView(row.Id.ToString(CultureInfo.InvariantCulture),
                metadata.RootElement.GetProperty("restricted").GetBoolean(),
                metadata.RootElement.GetProperty("reason").GetString()!, Offset(row.OccurredAt ?? row.CreatedAt), row.UserId ?? 0);
        }).ToArray(), page.Length > PageSize ? page[PageSize - 1].Id.ToString(CultureInfo.InvariantCulture) : null);
    }

    /// <summary>Yalnız platforma moderasiyasına və doğru restoran hədəfinə şikayət/tarixçə oxumağa icazə verir.</summary>
    private async Task<int> RequireAdminTargetAsync(int restaurantId, int targetId, CancellationToken token)
    {
        var actor = await access.RequireAsync(Admin, 0, token);
        if (!await targets.Query(row => row.Id == targetId && row.Visit.RestaurantId == restaurantId).AnyAsync(token))
            throw new NotFoundException(ErrorCode.ReviewNotFound);
        return actor;
    }

    /// <summary>İctimai rəyin icazəli sahələrini birbaşa SQL proyeksiyasında seçir.</summary>
    private static IQueryable<PublicReview> ProjectPublic(IQueryable<VisitFeedback> query)
        => query.Select(row => new PublicReview(row.Id, row.User.Name, row.Rating, row.Comment, Offset(row.CreatedAt),
            row.EditedAt.HasValue ? Offset(row.EditedAt.Value) : null, row.Reactions.Count(reaction => reaction.IsLiked),
            row.RepliedAt.HasValue ? new ReviewReplyView(row.ReplyBody!, Offset(row.RepliedAt.Value), false) : null));

    /// <summary>Müştərinin öz rəyini baxış statusu ilə göstərir; məhdudiyyət yeni rəy yaratmaqla aradan qalxmır.</summary>
    private static VisitFeedbackOption OwnOption(int? itemId, string? name, VisitFeedbackTarget? target, bool eligible)
    {
        var row = target?.Reviews.SingleOrDefault();
        var restricted = target?.IsRestricted == true;
        return new(itemId, name, target?.Version ?? 0, eligible && row is null, restricted, row is null ? null :
            new OwnReview(row.Id, row.Rating, row.Comment, Offset(row.CreatedAt), row.EditedAt.HasValue ? Offset(row.EditedAt.Value) : null,
                restricted ? "AwaitingAdminReview" : "Published"));
    }

    /// <summary>Yalnız tanınan iki rəy növünü qəbul edir, boş halda hər ikisini oxuyur.</summary>
    private static bool? IsService(string? kind) => kind switch
    {
        null => null,
        "service" => true,
        "food" => false,
        _ => throw new BadRequestException(ErrorCode.ReviewInvalid)
    };
}
