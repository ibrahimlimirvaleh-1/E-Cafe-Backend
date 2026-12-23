using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Services;
using ECafe.Domain.Constants;

namespace ECafe.Domain.Policies;

public static class SettlementReportPeriodPolicy
{
    /// <summary>Mövcud gün/həftə/ay qaydasını saxlayır; maliyyə hesabatına təqvim rübü və 12 aylıq il intervalı əlavə edir.</summary>
    public static DashboardPeriod Resolve(string period, DateOnly? from, DateOnly? to, string zone, DateTimeOffset now, int dayStartHour)
    {
        if (period is not (DashboardFilterCodes.Period.Quarter or DashboardFilterCodes.Period.Year))
            return DashboardReportPeriodPolicy.Resolve(period, from, to, zone, now, dayStartHour);
        if (dayStartHour is < 0 or > 12) throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        var local = RestaurantTimeZoneConverter.ToRestaurantLocalTime(now, zone);
        var today = DateOnly.FromDateTime((local.Hour < dayStartHour ? local.AddDays(-1) : local).DateTime);
        var reference = from ?? today;
        if (reference.Year is < 2000 or > 2100) throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        var first = period == DashboardFilterCodes.Period.Year ? new DateOnly(reference.Year, 1, 1) :
            new DateOnly(reference.Year, (reference.Month - 1) / 3 * 3 + 1, 1);
        var last = first.AddMonths(period == DashboardFilterCodes.Period.Year ? 12 : 3).AddDays(-1);
        if (from.HasValue && from != first || to.HasValue && to != last)
            throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        var start = Boundary(first, dayStartHour, zone);
        var end = Boundary(last.AddDays(1), dayStartHour, zone);
        return new(first, last, zone, start, end, Boundary(first.AddDays(-(last.DayNumber - first.DayNumber + 1)), dayStartHour, zone), start);
    }

    /// <summary>Hər ayın sərhədini eyni restoran saat qurşağı və mövcud report-day saatı ilə UTC-yə çevirir.</summary>
    public static DateTime Boundary(DateOnly date, int hour, string zone)
    {
        try { return RestaurantTimeZoneConverter.ToUtc(date.ToDateTime(new TimeOnly(hour, 0)), zone); }
        catch (ArgumentException) { throw new BadRequestException(ErrorCode.DashboardFilterInvalid); }
    }
}
