using ECafe.Domain.Constants;

namespace ECafe.Application.Services.RestaurantContract;

public static class ContractCalendar
{
    private static readonly TimeZoneInfo Baku = TimeZoneInfo.FindSystemTimeZoneById(RestaurantDefaults.TimeZone);

    /// <summary>Təqvim gününün Bakı vaxtı ilə başlanğıcını saxlanacaq UTC anına çevirir.</summary>
    public static DateTime MidnightUtc(DateTime date)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified), Baku);

    /// <summary>UTC anını müqavilə sənədində və təqvim seçimində istifadə edilən Bakı vaxtına çevirir.</summary>
    public static DateTime LocalTime(DateTime utc)
        => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Baku);

    /// <summary>API-nin UTC gecə yarısı ilə kodlaşdırdığı təqvim gününü qaytarır; bu, qüvvəyə minmə anı deyil.</summary>
    public static DateTime DateToken(DateTime utc)
        => DateTime.SpecifyKind(LocalTime(utc).Date, DateTimeKind.Utc);

    /// <summary>Adi yoxlama intervalını saxlayır, amma növbəti Bakı gecə yarısının ötürülməsinə imkan vermir.</summary>
    public static DateTime NextCheckUtc(DateTime utcNow, TimeSpan interval)
    {
        var midnight = MidnightUtc(LocalTime(utcNow).Date.AddDays(1));
        var periodicCheck = utcNow + interval;
        return midnight < periodicCheck ? midnight : periodicCheck;
    }
}
