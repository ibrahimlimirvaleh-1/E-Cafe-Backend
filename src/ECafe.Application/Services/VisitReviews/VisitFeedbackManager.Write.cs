using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.DTOs.VisitReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.VisitReviews;

public sealed partial class VisitFeedbackManager
{
    public Task<VisitFeedbackReceipt> CreateAsync(int restaurantId, int visitId, VisitFeedbackCreateRequest request, CancellationToken token)
    {
        if (visitId <= 0 || request.ItemId <= 0) throw new BadRequestException(ErrorCode.ReviewInvalid);
        var rating = RatingKey(request.Rating);
        var comment = RestaurantReviewPolicy.Comment(request.Comment);
        return MutateAsync(restaurantId, request.RequestId, Customer, "create",
            new { visitId, request.ItemId, request.ExpectedVersion, rating, comment }, async actor =>
        {
            await access.RequirePublicAsync(restaurantId, token);
            var owned = OwnedVisits(restaurantId, visitId, actor);
            if (!await owned.AnyAsync(token)) throw new NotFoundException(ErrorCode.ReviewNotFound);
            var eligible = ServedLines(owned, restaurantId, actor);
            if (!await eligible.AnyAsync(row => request.ItemId == null || row.ItemId == request.ItemId, token))
                throw new BusinessRuleException(ErrorCode.ReviewVisitIneligible);
            var target = await targets.QueryTracked(row => row.VisitId == visitId && row.ItemId == request.ItemId).SingleOrDefaultAsync(token);
            if (target is not null && await reviews.Query(row => row.TargetId == target.Id).AnyAsync(token))
                throw new BusinessRuleException(ErrorCode.ReviewAlreadyExists);
            CheckVersion(target?.Version ?? 0, request.ExpectedVersion);
            if (target is null)
            {
                target = new VisitFeedbackTarget { VisitId = visitId, ItemId = request.ItemId };
                await targets.Add(target);
            }

            checked { target.Version++; }
            var review = new VisitFeedback { Target = target, UserId = actor, Rating = request.Rating, Comment = comment, CreatedAt = Now() };
            await reviews.Add(review);
            return review;
        }, token);
    }

    public Task<VisitFeedbackReceipt> EditAsync(int restaurantId, int reviewId, ReviewEditRequest request, CancellationToken token)
    {
        var rating = RatingKey(request.Rating);
        var comment = RestaurantReviewPolicy.Comment(request.Comment);
        return MutateAsync(restaurantId, request.RequestId, Customer, "edit",
            new { reviewId, request.ExpectedVersion, rating, comment }, async actor =>
        {
            var row = await OwnedReviewAsync(restaurantId, reviewId, actor, token);
            CheckVersion(row.Target.Version, request.ExpectedVersion);
            if (row.Rating != request.Rating || row.Comment != comment)
            {
                row.Rating = request.Rating;
                row.Comment = comment;
                row.EditedAt = Now();
                row.Target.Version++;
            }
            return row;
        }, token);
    }

    public Task<VisitFeedbackReceipt> DeleteAsync(int restaurantId, int reviewId, ReviewVersionRequest request, CancellationToken token)
        => MutateAsync(restaurantId, request.RequestId, Customer, "delete", new { reviewId, request.ExpectedVersion }, async actor =>
        {
            var row = await OwnedReviewAsync(restaurantId, reviewId, actor, token);
            CheckVersion(row.Target.Version, request.ExpectedVersion);
            row.IsDeleted = true;
            row.Target.Version++;
            return row;
        }, token);

    public Task<VisitFeedbackReceipt> LikeAsync(int restaurantId, int reviewId, ReviewLikeRequest request, CancellationToken token)
        => MutateAsync(restaurantId, request.RequestId, Customer, "like", new { reviewId, request.ExpectedVersion, request.Liked }, async actor =>
        {
            await access.RequirePublicAsync(restaurantId, token);
            var row = await VisibleReviewAsync(restaurantId, reviewId, token);
            var reaction = await reactions.QueryTracked(value => value.ReviewId == reviewId && value.UserId == actor).SingleOrDefaultAsync(token);
            CheckVersion(reaction?.Version ?? 0, request.ExpectedVersion);
            if (reaction is null)
            {
                reaction = new VisitFeedbackReaction { ReviewId = reviewId, UserId = actor };
                await reactions.Add(reaction);
            }
            if (reaction.Version == 0 || reaction.IsLiked != request.Liked)
            {
                reaction.IsLiked = request.Liked;
                reaction.Version++;
            }
            return row;
        }, token);

    public Task<VisitFeedbackReceipt> ReplyAsync(int restaurantId, int reviewId, VisitFeedbackReplyRequest request, CancellationToken token)
    {
        var body = RequiredReviewText(request.Body);
        return MutateAsync(restaurantId, request.RequestId, Manager, "reply", new { reviewId, body }, async _ =>
        {
            var row = await VisibleReviewAsync(restaurantId, reviewId, token, includeUnavailableItems: true);
            if (row.ReplyBody is not null) throw new BusinessRuleException(ErrorCode.ReviewChanged);
            row.ReplyBody = body;
            row.RepliedAt = Now();
            return row;
        }, token);
    }

    public Task<VisitFeedbackReceipt> ReportAsync(int restaurantId, int reviewId, ReviewReportRequest request, CancellationToken token)
    {
        var reason = RequiredReviewText(request.Reason);
        return MutateAsync(restaurantId, request.RequestId, Manager, "report", new { reviewId, reason }, async actor =>
        {
            var row = await VisibleReviewAsync(restaurantId, reviewId, token, includeUnavailableItems: true);
            await reports.Add(new VisitFeedbackReport { ReviewId = row.Id, ReportedByUserId = actor, CreatedAt = Now(), Reason = reason });
            return row;
        }, token);
    }

    public Task<VisitFeedbackReceipt> ModerateAsync(int restaurantId, int targetId, ReviewModerationRequest request, CancellationToken token)
    {
        var reason = RequiredReviewText(request.Reason);
        return MutateAsync(restaurantId, request.RequestId, Admin, "moderate",
            new { targetId, request.ExpectedVersion, request.Restricted, reason }, async _ =>
        {
            var target = await targets.QueryTracked(row => row.Id == targetId && row.Visit.RestaurantId == restaurantId)
                .SingleOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReviewNotFound);
            CheckVersion(target.Version, request.ExpectedVersion);
            var row = await reviews.QueryTracked(value => value.TargetId == targetId).IgnoreQueryFilters()
                .OrderByDescending(value => value.Id).FirstOrDefaultAsync(token) ?? throw new NotFoundException(ErrorCode.ReviewNotFound);
            row.Target = target;
            target.IsRestricted = request.Restricted;
            target.Version++;
            return row;
        }, token, reason);
    }

    /// <summary>Yalnız cari müştəriyə və düzgün restorana aid aktiv rəy üzərində şəxsi əməliyyatı açır.</summary>
    private async Task<VisitFeedback> OwnedReviewAsync(int restaurantId, int reviewId, int actor, CancellationToken token)
        => await reviews.QueryTracked(row => row.Id == reviewId && row.UserId == actor && row.Target.Visit.CustomerUserId == actor &&
                row.Target.Visit.RestaurantId == restaurantId).Include(row => row.Target).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.ReviewNotFound);

    /// <summary>Bəyənmə və menecer yazıları üçün uyğun görünürlüyü tətbiq edir; gizli və yad rəyləri açmır.</summary>
    private async Task<VisitFeedback> VisibleReviewAsync(int restaurantId, int reviewId, CancellationToken token, bool includeUnavailableItems = false)
        => await Visible(restaurantId, includeUnavailableItems).AsTracking().Include(row => row.Target).SingleOrDefaultAsync(row => row.Id == reviewId, token)
            ?? throw new NotFoundException(ErrorCode.ReviewNotFound);

    /// <summary>Cavab və səbəb üçün mövcud mətn ölçüsünü saxlayır və boş qeydi rədd edir.</summary>
    private static string RequiredReviewText(string? text)
        => RestaurantReviewPolicy.RequiredText(RestaurantReviewPolicy.Comment(text));
}
