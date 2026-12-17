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

    /// <summary>Ulduzu 1–5 tam ədəd saxlayır; mövcud mətn sütununun 1000 simvol həddini yeni biznes limiti olmadan qoruyur.</summary>
    public static string? Comment(int rating, string? text)
    {
        if (rating is < 1 or > 5 || text?.Length > MaxCommentLength || text?.Contains('\0') == true)
            throw new BusinessRuleException(ErrorCode.ReviewInvalid);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>Cavab və əsaslandırmanı boş buraxmır; mətnə yeni biznes uzunluğu və ya müddət qaydası əlavə etmir.</summary>
    public static string RequiredText(string? text)
        => string.IsNullOrWhiteSpace(text) || text.Contains('\0')
            ? throw new BusinessRuleException(ErrorCode.ReviewInvalid) : text.Trim();
}
