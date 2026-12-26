using ECafe.Application.Common.Exceptions;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;

namespace ECafe.Domain.Policies;

public static class ReportDaySettingPolicy
{
    /// <summary>Restoran kilidi daxilində saat və versiyanı birlikdə dəyişir; köhnə ekranın yeni ayarı səssiz əvəzləməsinə yol vermir.</summary>
    public static void Apply(Restaurant restaurant, int? hour, long? expectedVersion)
    {
        if (!hour.HasValue && !expectedVersion.HasValue) return;
        if (hour is null or < 0 or > 12 || expectedVersion is null or <= 0)
            throw new BadRequestException(ErrorCode.DashboardFilterInvalid);
        if (expectedVersion != restaurant.ReportDayVersion)
            throw new BusinessRuleException(ErrorCode.ReportDayChanged);
        if (hour == restaurant.ReportDayStartHour) return;
        restaurant.ReportDayStartHour = hour.Value;
        restaurant.ReportDayVersion = checked(restaurant.ReportDayVersion + 1);
    }
}
