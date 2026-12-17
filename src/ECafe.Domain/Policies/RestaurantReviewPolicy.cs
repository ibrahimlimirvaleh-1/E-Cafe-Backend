using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using StatusType = ECafe.Domain.Enums.StatusType;
using System.Linq.Expressions;

namespace ECafe.Domain.Policies;

public static class RestaurantReviewPolicy
{
    public const int MaxCommentLength = 1000;
    public const int PageSize = 20;
    public const decimal MinimumRating = 1m;
    public const decimal MaximumRating = 5m;
    public const decimal RatingStep = 0.1m;
    private static readonly int Served = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served);
    private static readonly int Closed = StatusIds.Build(StatusType.Order, (int)OrderStatus.Closed);
    private static readonly int ClosedSession = StatusIds.TableSession(TableSessionStatus.Closed);
    public static Expression<Func<TableSession, bool>> EligibleVisit { get; } = session =>
        !session.IsDeleted && session.StatusId == ClosedSession && session.ClosedAt != null && session.Orders.Any(order =>
            !order.IsDeleted && order.RestaurantId == session.RestaurantId && order.TableSessionId == session.Id &&
            order.TableId == session.TableId && order.ServedAt != null && (order.StatusId == Served || order.StatusId == Closed) &&
            order.OrderItems.Any(line => !line.IsDeleted && line.Quantity > line.CancelledQuantity && line.CancelledQuantity >= 0));
    private static readonly Func<TableSession, bool> IsEligible = EligibleVisit.Compile();

    /// <summary>Bağlanmış hesabı və faktiki təqdim olunmuş ən az bir məhsulu tələb edir; sonrakı refund bu tarixi xidmət faktını silmir.</summary>
    public static string Eligibility(TableSession session)
    {
        if (session.IsDeleted || session.StatusId != StatusIds.TableSession(TableSessionStatus.Closed) || session.ClosedAt is null)
            return "AccountOpen";
        return IsEligible(session) ? "Eligible" : "ServiceNotReceived";
    }

    /// <summary>1–5 aralığında 0.1 addımını yuvarlaqlaşdırmadan yoxlayır; tam qiymətin əvvəlki receipt fingerprint-ini saxlayır.</summary>
    public static decimal NormalizeRating(decimal rating)
    {
        if (rating < MinimumRating || rating > MaximumRating || rating % RatingStep != 0)
            throw new BusinessRuleException(ErrorCode.ReviewInvalid);
        return rating == decimal.Truncate(rating) ? decimal.Truncate(rating) : decimal.Round(rating, 1);
    }

    /// <summary>Mövcud mətn sütununun 1000 simvol həddini qoruyur və boş qeydi null kimi saxlayır.</summary>
    public static string? Comment(string? text)
    {
        if (text?.Length > MaxCommentLength || text?.Contains('\0') == true)
            throw new BusinessRuleException(ErrorCode.ReviewInvalid);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>Cavab və əsaslandırmanı boş buraxmır; mətnə yeni biznes uzunluğu və ya müddət qaydası əlavə etmir.</summary>
    public static string RequiredText(string? text)
        => string.IsNullOrWhiteSpace(text) || text.Contains('\0')
            ? throw new BusinessRuleException(ErrorCode.ReviewInvalid) : text.Trim();
}
