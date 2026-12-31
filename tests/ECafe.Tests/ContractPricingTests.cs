using ECafe.Application.Common.Exceptions;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Exceptions;
using Xunit;

namespace ECafe.Tests;

public sealed class ContractPricingTests
{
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
