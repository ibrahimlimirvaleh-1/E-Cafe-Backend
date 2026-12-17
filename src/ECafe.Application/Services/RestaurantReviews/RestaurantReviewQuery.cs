using ECafe.Domain.Entities;

namespace ECafe.Application.Services.RestaurantReviews;

public static class RestaurantReviewQuery
{
    /// <summary>Tarixi ziyarətsiz və gizli/silinmiş rəyi bütün public siyahı və aggregate-lərdən eyni predikatla çıxarır.</summary>
    public static IQueryable<Review> Visible(this IQueryable<Review> query)
        => query.Where(row => !row.IsDeleted && row.TableSessionId != null && row.VisitState != null &&
            !row.VisitState.IsRestricted && row.VisitState.Session.RestaurantId == row.RestaurantId &&
            row.VisitState.Session.CustomerUserId == row.UserId && !row.User.IsDeleted);
}
