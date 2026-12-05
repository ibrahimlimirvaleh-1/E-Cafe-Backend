using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Services;

namespace ECafe.Application.Services.TableSessions.Concrete;

public static class TableSessionCloseReviewPolicy
{
    /// <summary>Növbəti baxış vaxtını və ya sessiyanın təhvil/işgünü həddini UTC-də tapır; gecəyarısı və DST keçidlərini yerli cədvəldən hesablayır.</summary>
    public static DateTime GetDueAt(TableSession session)
    {
        if (session.CloseReviewDueAt is { } dueAt) return dueAt;
        return GetWalkInMustVacateAt(session) ?? GetBusinessClosingAt(session) ??
            DateTime.SpecifyKind(session.OpenedAt, DateTimeKind.Utc);
    }

    /// <summary>Walk-in üçün ilkin təhvil həddini saxlayır; razılaşdırılmış yeni bağlanış daha erkəndirsə onu göstərir, növbəti rezervasiya buferini uzatmır.</summary>
    public static DateTime? GetWalkInMustVacateAt(TableSession session)
    {
        if (session.ReservationId.HasValue || session.MustVacateAt is not { } agreed) return null;
        var closing = GetBusinessClosingAt(session);
        return closing.HasValue && closing.Value < agreed ? closing.Value : agreed;
    }

    /// <summary>Sessiyanın açıldığı növbənin cari bağlanışını yerli cədvəldən UTC-yə çevirir; korlanmış saat avtomatik bağlanış yaratmır.</summary>
    private static DateTime? GetBusinessClosingAt(TableSession session)
    {
        var restaurant = session.Restaurant;
        var opened = new DateTimeOffset(DateTime.SpecifyKind(session.OpenedAt, DateTimeKind.Utc));
        var local = RestaurantTimeZoneConverter.ToRestaurantLocalTime(opened, restaurant?.TimeZone);
        if (restaurant is not null && RestaurantWorkingHoursCalculator.TryGetActiveInterval(
                restaurant.WorkingHours.Where(hour => !hour.IsDeleted), local, out var interval))
        {
            try { return RestaurantTimeZoneConverter.ToUtc(interval.EndsAt.DateTime, restaurant.TimeZone); }
            catch (ArgumentException) { /* Etibarsız cədvəl sessiyanı bağlamır, əl ilə yoxlamaya yönəldir. */ }
        }
        return null;
    }

    /// <summary>Bağlanmamış sessiyanın işgünü və ya menecerin seçdiyi növbəti baxış vaxtı bitdikdə əlavə yoxlama tələb edir.</summary>
    public static bool RequiresReview(TableSession session, DateTime nowUtc)
        => !session.IsDeleted && session.StatusId == StatusIds.TableSession(TableSessionStatus.Open) &&
           session.ClosedAt == null && GetDueAt(session) <= nowUtc;
}
