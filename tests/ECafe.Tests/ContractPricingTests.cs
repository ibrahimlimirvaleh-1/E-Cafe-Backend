using ECafe.Application.Common.Exceptions;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.RestaurantContract;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class ContractPricingTests
{
    [Fact]
    public void ContractWorkerDoesNotWaitForTheRegularTickAcrossBakuMidnight()
    {
        var day = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var midnight = new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);
        var interval = TimeSpan.FromHours(1);
        Assert.Equal(midnight, ContractCalendar.MidnightUtc(day));
        Assert.Equal(day, ContractCalendar.DateToken(midnight));
        Assert.Equal(midnight, ContractCalendar.NextCheckUtc(midnight.AddMinutes(-17), interval));
        Assert.Equal(midnight.AddHours(-1), ContractCalendar.NextCheckUtc(midnight.AddHours(-2), interval));
        Assert.Equal(midnight.AddHours(1), ContractCalendar.NextCheckUtc(midnight, interval));
    }

    [Fact]
    public void ContractExpiryPolicyKeepsTheUnpricedEqualityAndOpenEndedRules()
    {
        var cutoff = new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc);
        var legacy = new ECafe.Domain.Entities.RestaurantContract { EndDate = cutoff };
        var priced = new ECafe.Domain.Entities.RestaurantContract { EndDate = cutoff, PackageFee = 169m };
        var open = new ECafe.Domain.Entities.RestaurantContract();
        var ended = RestaurantContractEndPolicy.EndedAt(cutoff).Compile();
        var active = RestaurantContractEndPolicy.NotEndedAt(cutoff).Compile();
        Assert.True(active(legacy));
        Assert.True(active(open));
        Assert.False(active(priced));
        Assert.True(ended(priced));
        Assert.False(RestaurantContractEndPolicy.HasEnded(legacy, cutoff));
        Assert.False(ended(open));
        Assert.True(RestaurantContractEndPolicy.HasEnded(legacy, cutoff.AddSeconds(1)));
    }

    [Fact]
    public void TwoMonthsAndOneCaptureUseThePublishedRate()
    {
        var quote = ContractPricingPolicy.Calculate(59m, new(2027, 1, 31), new(2027, 3, 31), true, 30m);
        Assert.Equal(118m, quote.PackageFee);
        Assert.Equal(30m, quote.PanoramaCaptureFee);
        Assert.Equal(148m, quote.Total);
        Assert.Equal(118m, ContractPricingPolicy.Calculate(59m, new(2027, 3, 31), new(2027, 5, 31), true, null).Total);
    }

    [Fact]
    public void MonthEndAnchorAndLeapYearDetermineThePartialCycle()
    {
        Assert.Equal(148.39m, ContractPricingPolicy.Calculate(100m, new(2028, 1, 31), new(2028, 3, 15), false, null).Total);
        Assert.Equal(60m, ContractPricingPolicy.Calculate(120m, new(2027, 6, 10), new(2027, 6, 25), false, null).Total);
    }

    [Fact]
    public void CaptureNeedsPanoramaAndAmountsUseExactCents()
    {
        Assert.Equal(ErrorCode.ContractPanoramaFeeInvalid,
            Assert.Throws<BadRequestException>(() => ContractPricingPolicy.Calculate(59m, new(2027, 1, 1), new(2027, 2, 1), false, 30m)).Code);
        Assert.Equal(ErrorCode.PackageInvalidPrice, Assert.Throws<BadRequestException>(() => ContractPricingPolicy.ValidateMonthlyPrice(59.001m)).Code);
        Assert.Equal(ErrorCode.PackageInvalidPrice, Assert.Throws<BadRequestException>(() => ContractPricingPolicy.ValidateMonthlyPrice(0m)).Code);
    }
}
