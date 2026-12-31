using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.Packages;

public static class ContractPricingPolicy
{
    private const decimal MaximumEntry = 99_999_999.99m;

    /// <summary>Qaralama və versiyada aylıq tarifi AZN qəpik dəqiqliyində yoxlayır.</summary>
    public static decimal ValidateMonthlyPrice(decimal value)
    {
        if (value <= 0 || !IsMoney(value))
            throw new BadRequestException(ErrorCode.PackageInvalidPrice);
        return value;
    }

    /// <summary>Tam ayları başlanğıc tarixindən sayır, qalan günləri aid dövrə bölür və yekunu bir dəfə qəpiyə yuvarlaqlaşdırır.</summary>
    public static ContractPricingResponse Calculate(decimal monthlyPrice, DateOnly start, DateOnly end,
        bool panoramaAgreed, decimal? captureFee)
    {
        ValidateMonthlyPrice(monthlyPrice);
        if (end <= start)
            throw new BadRequestException(ErrorCode.ContractEndDateMustBeAfterStartDate);
        var fee = captureFee ?? 0m;
        if (!IsMoney(fee) || (fee > 0 && !panoramaAgreed))
            throw new BadRequestException(ErrorCode.ContractPanoramaFeeInvalid);

        var months = (end.Year - start.Year) * 12 + end.Month - start.Month;
        var boundary = start.AddMonths(months);
        if (boundary > end)
            boundary = start.AddMonths(--months);
        var days = end.DayNumber - boundary.DayNumber;
        var cycleDays = days == 0 ? 1 : CycleDays(start, boundary, months);
        var packageFee = decimal.Round(monthlyPrice * (months + (decimal)days / cycleDays), 2, MidpointRounding.AwayFromZero);
        var total = packageFee + fee;
        if (total <= 0)
            throw new BadRequestException(ErrorCode.ContractAmountMustBeGreaterThanZero);
        return new(monthlyPrice, packageFee, fee, total);
    }

    /// <summary>Son natamam dövrün real gün sayını, dekabrın son təmsil olunan ilində də, müəyyən edir.</summary>
    private static int CycleDays(DateOnly start, DateOnly boundary, int months)
        => boundary is { Year: 9999, Month: 12 }
            ? 31 - boundary.Day + start.Day
            : start.AddMonths(months + 1).DayNumber - boundary.DayNumber;

    /// <summary>Məbləğin saxlanma həddini və maksimum iki onluq rəqəmi yoxlayır.</summary>
    private static bool IsMoney(decimal value) => value >= 0 && value <= MaximumEntry && decimal.Round(value, 2) == value;
}
