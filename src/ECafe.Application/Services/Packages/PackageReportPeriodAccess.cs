using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Repositories.RestaurantContract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Domain.Services;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Packages;

public sealed class PackageReportPeriodAccess(IRestaurantContractRepository contracts) : IPackageReportPeriodAccess
{
    public async Task<DashboardPeriod> ConstrainAsync(DashboardScope scope, DashboardPeriod requested, int dayStartHour, CancellationToken token)
    {
        if (scope.Role != RoleCode.Owner)
            return requested;

        var actorRole = (int)RoleCode.Owner;
        var owned = contracts.Query(value => (!scope.RestaurantId.HasValue || value.RestaurantId == scope.RestaurantId)
            && value.Restaurant.IsActive && value.Restaurant.UserRestaurants.Any(assignment => assignment.UserId == scope.UserId && assignment.RoleId == actorRole
                && assignment.IsActive && assignment.User.IsActive));
        if (!await owned.AnyAsync(value => value.PackageActivatedAt != null, token))
            return requested;
        if (!scope.RestaurantId.HasValue)
            throw new BadRequestException(ErrorCode.RestaurantContextRequired);

        var periods = await owned.Where(PackageReportHistoryPolicy.GrantsReports()).Where(value =>
                (value.PackageActivatedAt ?? value.StartDate) < requested.EndUtc && (value.EndDate == null || value.EndDate > requested.StartUtc)
                && (value.SupersededAt == null || value.SupersededAt > requested.StartUtc)
                && (value.PackageTerminatedAt == null || value.PackageTerminatedAt > requested.StartUtc))
            .Select(value => new { Start = value.PackageActivatedAt ?? value.StartDate,
                value.EndDate, value.SupersededAt, value.PackageTerminatedAt }).ToListAsync(token);
        var intervals = periods.Select(value => (value.Start,
            Earliest(requested.EndUtc, value.EndDate, value.SupersededAt, value.PackageTerminatedAt)));
        return Intersect(requested, dayStartHour, intervals);
    }

    /// <summary>Hesabatın və CSV-nin istifadə etdiyi eyni fasiləsiz hüquq intervalını saxlayır.</summary>
    public static DashboardPeriod Intersect(DashboardPeriod requested, int dayStartHour, IEnumerable<(DateTime Start, DateTime End)> periods)
    {
        var bounds = periods.Select(value =>
                (Start: value.Start > requested.StartUtc ? value.Start : requested.StartUtc,
                    End: value.End < requested.EndUtc ? value.End : requested.EndUtc))
            .Where(value => value.Start < value.End).OrderBy(value => value.Start).ToArray();
        if (bounds.Length == 0)
            throw new ForbiddenException(ErrorCode.PackageModuleUnavailable);
        var windows = new List<DashboardReportWindow> { new(bounds[0].Start, bounds[0].End) };
        foreach (var current in bounds.Skip(1))
        {
            var last = windows[^1];
            if (current.Start > last.EndUtc)
                windows.Add(new(current.Start, current.End));
            else if (current.End > last.EndUtc)
                windows[^1] = last with { EndUtc = current.End };
        }
        if (windows.Count > 1)
            throw new BadRequestException(ErrorCode.PackageReportPeriodsSeparated,
                new DashboardReportAccessOptions(requested.From, requested.To, requested.TimeZone, dayStartHour, windows));
        return Slice(requested, dayStartHour, windows[0]) with { IsPackageRestricted = true };
    }

    /// <summary>UTC sərhədlərini günə yuvarlaqlaşdırmadan saxlayır və icazəsiz əvvəlki dövr müqayisəsi yaratmır.</summary>
    public static DashboardPeriod Slice(DashboardPeriod requested, int dayStartHour, DashboardReportWindow window)
    {
        var (start, end) = window;
        return requested with
        {
            From = ReportDay(start, requested.TimeZone, dayStartHour),
            To = ReportDay(end.AddTicks(-1), requested.TimeZone, dayStartHour),
            StartUtc = start,
            EndUtc = end,
            PreviousStartUtc = start,
            PreviousEndUtc = start
        };
    }

    /// <summary>Qüvvədə olan müqavilə intervalının ilk bitmə sərhədini seçir.</summary>
    private static DateTime Earliest(DateTime limit, DateTime? end, DateTime? superseded, DateTime? terminated)
        => new[] { limit, end ?? limit, superseded ?? limit, terminated ?? limit }.Min();

    /// <summary>UTC sərhədini filialın iş günü başlanğıcına uyğun hesabat tarixinə çevirir.</summary>
    private static DateOnly ReportDay(DateTime time, string timeZone, int hour)
        => DateOnly.FromDateTime(RestaurantTimeZoneConverter.ToRestaurantLocalTime(time, timeZone).DateTime.AddHours(-hour));
}
