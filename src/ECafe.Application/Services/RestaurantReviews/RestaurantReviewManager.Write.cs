using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.RestaurantReviews;

public sealed partial class RestaurantReviewManager
{
    private const string ReactionKind = "like";

    public Task<ReviewOperationReceipt> CreateAsync(int restaurantId, ReviewWriteRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rating = RestaurantReviewPolicy.NormalizeRating(request.Rating);
        var comment = RestaurantReviewPolicy.Comment(request.Comment);
        return MutateAsync(restaurantId, request.RequestId, "create", request with { Rating = rating, Comment = comment }, RestaurantReviewAccess.Customer, async actor =>
        {
            await access.RequirePublicAsync(restaurantId, token);
            var eligible = sessions.Query().Where(RestaurantReviewPolicy.EligibleVisit).Select(row => row.Id);
            var session = await sessions.Query(row => row.Id == request.VisitId && row.RestaurantId == restaurantId && row.CustomerUserId == actor &&
                row.Table.RestaurantId == restaurantId).Select(row => new { row.Id, Eligible = eligible.Contains(row.Id) }).SingleOrDefaultAsync(token)
                ?? throw new NotFoundException(ErrorCode.ReviewNotFound);
            if (!session.Eligible) throw new BusinessRuleException(ErrorCode.ReviewVisitIneligible);
            if (await reviews.Query(row => row.TableSessionId == session.Id).AnyAsync(token)) throw new BusinessRuleException(ErrorCode.ReviewAlreadyExists);
            var state = await visits.QueryTracked(row => row.Id == session.Id).SingleOrDefaultAsync(token);
            EnsureVersion(state?.Version ?? 0, request.ExpectedVersion);
            if (state is null) { state = new ReviewVisitState { Id = session.Id }; await visits.Add(state); }
            state.Version++;
            var row = new Review { RestaurantId = restaurantId, UserId = actor, TableSessionId = session.Id,
                Rating = rating, Comment = comment };
            await reviews.Add(row);
            return row;
        }, token);
    }

    public Task<ReviewOperationReceipt> EditAsync(int restaurantId, int reviewId, ReviewEditRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rating = RestaurantReviewPolicy.NormalizeRating(request.Rating);
        var comment = RestaurantReviewPolicy.Comment(request.Comment);
        return MutateAsync(restaurantId, request.RequestId, "edit", new { reviewId, request.ExpectedVersion, Rating = rating, comment },
            RestaurantReviewAccess.Customer, async actor =>
        {
            var row = await OwnAsync(restaurantId, reviewId, actor, token);
            EnsureVersion(row.VisitState!.Version, request.ExpectedVersion);
            if (row.Rating != rating || row.Comment != comment)
            { row.Rating = rating; row.Comment = comment; row.VisitState.Version++; }
            return row;
        }, token);
    }

    public Task<ReviewOperationReceipt> DeleteAsync(int restaurantId, int reviewId, ReviewVersionRequest request, CancellationToken token)
        => MutateAsync(restaurantId, request.RequestId, "delete", new { reviewId, request.ExpectedVersion }, RestaurantReviewAccess.Customer, async actor =>
        {
            var row = await OwnAsync(restaurantId, reviewId, actor, token);
            EnsureVersion(row.VisitState!.Version, request.ExpectedVersion);
            row.IsDeleted = true;
            row.VisitState.Version++;
            return row;
        }, token);

    public Task<ReviewOperationReceipt> LikeAsync(int restaurantId, int reviewId, ReviewLikeRequest request, CancellationToken token)
        => MutateAsync(restaurantId, request.RequestId, ReactionKind, new { reviewId, request.ExpectedVersion, request.Liked }, RestaurantReviewAccess.Reaction, async actor =>
        {
            await access.RequirePublicAsync(restaurantId, token);
            var row = await VisibleAsync(restaurantId, reviewId, token);
            if (row.UserId == actor) throw new BusinessRuleException(ErrorCode.ReviewSelfReaction);
            if (await access.IsRestaurantMemberAsync(actor, restaurantId, token)) throw new ForbiddenException(ErrorCode.AccessDenied);
            var reaction = await reactions.QueryTracked(value => value.ReviewId == reviewId && value.UserId == actor).SingleOrDefaultAsync(token);
            EnsureVersion(reaction?.Version ?? 0, request.ExpectedVersion);
            if (reaction is null)
            { reaction = new ReviewReaction { ReviewId = reviewId, UserId = actor }; await reactions.Add(reaction); }
            if (reaction.Version == 0 || reaction.IsLiked != request.Liked)
            { reaction.IsLiked = request.Liked; reaction.Version++; }
            return row;
        }, token);

    public Task<ReviewOperationReceipt> ReplyAsync(int restaurantId, int reviewId, ReviewReplyRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = RestaurantReviewPolicy.RequiredText(request.Body);
        return SaveReplyAsync(restaurantId, reviewId, request.RequestId, request.ExpectedVersion, body, token);
    }

    public Task<ReviewOperationReceipt> DeleteReplyAsync(int restaurantId, int reviewId, ReviewVersionRequest request, CancellationToken token)
        => SaveReplyAsync(restaurantId, reviewId, request.RequestId, request.ExpectedVersion, null, token);

    /// <summary>Cavabın müstəqil versiyasını yoxlayır; rəy redaktəsi və silinmiş cavabın köhnə tabı ilə yarışa imkan vermir.</summary>
    private Task<ReviewOperationReceipt> SaveReplyAsync(int restaurantId, int reviewId, Guid requestId, int expected, string? body, CancellationToken token)
        => MutateAsync(restaurantId, requestId, body is null ? "deleteReply" : "reply", new { reviewId, expected, body }, RestaurantReviewAccess.Manager, async actor =>
        {
            var row = await VisibleAsync(restaurantId, reviewId, token);
            var reply = await replies.QueryTracked(value => value.ReviewId == reviewId).SingleOrDefaultAsync(token);
            if (reply?.Body is not null && reply.ChangedByUserId != actor) throw new ForbiddenException(ErrorCode.AccessDenied);
            EnsureVersion(reply?.Version ?? 0, expected);
            if (reply is null) { reply = new ReviewReply { ReviewId = reviewId }; await replies.Add(reply); }
            if (reply.Version == 0 || reply.Body != body)
            {
                reply.IsEdited = body is not null && reply.Body is not null;
                reply.Body = body; reply.Version++; reply.ChangedByUserId = actor; reply.ChangedAt = Now();
            }
            return row;
        }, token);

    public Task<ReviewOperationReceipt> ReportAsync(int restaurantId, int reviewId, ReviewReportRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = RestaurantReviewPolicy.RequiredText(request.Reason);
        return MutateAsync(restaurantId, request.RequestId, "report", new { reviewId, reason }, RestaurantReviewAccess.Manager, async actor =>
        {
            var row = await VisibleAsync(restaurantId, reviewId, token);
            await reports.Add(new ReviewReport { ReviewId = row.Id, ReportedByUserId = actor, CreatedAt = Now(), Reason = reason });
            return row;
        }, token);
    }

    public Task<ReviewOperationReceipt> ModerateAsync(int restaurantId, int visitId, ReviewModerationRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = RestaurantReviewPolicy.RequiredText(request.Reason);
        return MutateAsync(restaurantId, request.RequestId, "moderate", new { visitId, request.ExpectedVersion, request.Restricted, reason }, RestaurantReviewAccess.Admin, async _ =>
        {
            var state = await visits.QueryTracked(row => row.Id == visitId && row.Session.RestaurantId == restaurantId).SingleOrDefaultAsync(token)
                ?? throw new NotFoundException(ErrorCode.ReviewNotFound);
            EnsureVersion(state.Version, request.ExpectedVersion);
            var row = await reviews.QueryTracked(value => value.TableSessionId == visitId && value.RestaurantId == restaurantId)
                .IgnoreQueryFilters().OrderByDescending(value => value.Id).FirstOrDefaultAsync(token)
                ?? throw new NotFoundException(ErrorCode.ReviewNotFound);
            state.IsRestricted = request.Restricted;
            state.Version++;
            return row;
        }, token, new { restricted = request.Restricted, reason });
    }
}
