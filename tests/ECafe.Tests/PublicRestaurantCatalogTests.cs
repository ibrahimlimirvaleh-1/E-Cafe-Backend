using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed class PublicRestaurantCatalogTests
{
    [Fact]
    public async Task EligibilityAndBrandsUseWholePublicCatalogNotThePage()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var list = await f.ListAsync(size: 1);
        Assert.Equal(5, list.TotalCount);
        Assert.Single(list.Items);
        var brand = Assert.Single(await f.Service.GetPublicRestaurantGroupsAsync());
        Assert.Equal(3001, brand.Id);
        Assert.Equal("Test brand", brand.Name);
        var all = await f.ListAsync();
        Assert.Contains(all.Items, row => row.RestaurantGroupId == null);
        Assert.DoesNotContain(all.Items, row => row.Id is 2006 or 2007);
        Assert.Empty(f.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task AndFilteringAndGlobalTotalPrecedePagination()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var filter = new PublicRestaurantCatalogFilter(OpenNow: true, MaxDepositAmount: 20);
        var page1 = await f.ListAsync(filter, search: "Catalog", page: 1, size: 1);
        var page2 = await f.ListAsync(filter, search: "Catalog", page: 2, size: 1);
        Assert.Equal(3, page1.TotalCount);
        Assert.Equal(3, page2.TotalCount);
        Assert.Equal(3, page2.TotalPages);
        Assert.Equal(2001, Assert.Single(page1.Items).Id);
        Assert.Equal(2002, Assert.Single(page2.Items).Id);
        var brand = await f.ListAsync(filter with { RestaurantGroupId = 3001 });
        Assert.Equal(1, brand.TotalCount);
        Assert.Equal(2001, Assert.Single(brand.Items).Id);
        Assert.Empty((await f.ListAsync(filter, search: "does-not-exist")).Items);
        Assert.Empty((await f.ListAsync(filter, page: 4, size: 1)).Items);
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData("0", 1)]
    [InlineData("12.009", 2)]
    [InlineData("12.01", 3)]
    [InlineData("20", 4)]
    [InlineData("79228162514264337593543950335", 5)]
    public async Task MaximumIsInclusiveZeroIsValidAndBlankIsUnlimited(string? max, int expected)
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var amount = max == null ? (decimal?)null : decimal.Parse(max, System.Globalization.CultureInfo.InvariantCulture);
        var list = await f.ListAsync(new(MaxDepositAmount: amount));
        Assert.Equal(expected, list.TotalCount);
        Assert.All(list.Items, row => Assert.True(!amount.HasValue || row.DepositAmount <= amount));
    }

    [Fact]
    public async Task NoRuleMeansZeroAndDepositFreeCombinesWithOtherFilters()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var free = Assert.Single((await f.ListAsync(new(DepositFreeOnly: true))).Items);
        Assert.Equal(2004, free.Id);
        Assert.Equal(0m, free.DepositAmount);
        Assert.Equal(PublicRestaurantCatalogFixture.Today, free.DepositDate);
        Assert.Empty((await f.ListAsync(new(OpenNow: true, DepositFreeOnly: true))).Items);
        var future = await f.ListAsync(new(DepositFreeOnly: true), date: PublicRestaurantCatalogFixture.Today.AddDays(10));
        Assert.Equal(5, future.TotalCount);
        Assert.All(future.Items, row => Assert.Equal(0m, row.DepositAmount));
    }

    [Fact]
    public async Task OmittedDateUsesEachLocalCalendarDateButExplicitDateIsTheSameForEveryCard()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var defaultCards = (await f.ListAsync()).Items;
        Assert.Equal(PublicRestaurantCatalogFixture.Today, defaultCards.Single(row => row.Id == 2001).DepositDate);
        var la = defaultCards.Single(row => row.Id == 2002);
        Assert.Equal(PublicRestaurantCatalogFixture.Today.AddDays(-1), la.DepositDate);
        Assert.Equal(10m, la.DepositAmount);
        var explicitCards = (await f.ListAsync(date: PublicRestaurantCatalogFixture.Today)).Items;
        Assert.All(explicitCards, row => Assert.Equal(PublicRestaurantCatalogFixture.Today, row.DepositDate));
        Assert.Equal(99m, explicitCards.Single(row => row.Id == 2002).DepositAmount);
    }

    [Theory]
    [InlineData("2026-12-14T17:00:00Z", true)]
    [InlineData("2026-12-14T22:59:59Z", true)]
    [InlineData("2026-12-14T23:00:00Z", false)]
    public async Task OpenNowUsesOvernightIntervalAndExclusiveClosingNotReservationDate(string now, bool expected)
    {
        await using var f = new PublicRestaurantCatalogFixture(now: DateTimeOffset.Parse(now));
        await f.SeedAsync();
        var all = await f.ListAsync(date: new(2030, 1, 1));
        Assert.Equal(expected, all.Items.Single(row => row.Id == 2001).IsOpen);
        Assert.False(all.Items.Single(row => row.Id == 2004).IsOpen);
        var open = await f.ListAsync(new(OpenNow: true), date: new(2030, 1, 1));
        Assert.Equal(expected, open.Items.Any(row => row.Id == 2001));
        Assert.All(open.Items, row => Assert.True(row.IsOpen));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task NonpositiveGroupIsBadRequestButUnknownPositiveGroupIsEmpty(int group)
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        Assert.Equal(ErrorCode.InvalidRestaurantGroupId,
            (await Assert.ThrowsAsync<BadRequestException>(() => f.ListAsync(new(RestaurantGroupId: group)))).Code);
        Assert.Equal(0, (await f.ListAsync(new(RestaurantGroupId: 9999))).TotalCount);
    }

    [Fact]
    public async Task NegativeMaximumIsBadRequestAndCancelledRequestStopsReading()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        Assert.Equal(ErrorCode.CatalogDepositAmountInvalid,
            (await Assert.ThrowsAsync<BadRequestException>(() => f.ListAsync(new(MaxDepositAmount: -0.01m)))).Code);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.GetPublicRestaurantsAsync(new(), null, null,
            cancellationToken: new CancellationToken(true)));
    }

    [Fact]
    public async Task IneligibleAndSoftDeletedOnlyBrandsNeverAppear()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var hidden = await f.Db.Restaurants.SingleAsync(row => row.Id == 2006);
        hidden.RestaurantGroup = new RestaurantGroup { Id = 3002, Name = "Hidden brand" };
        f.Db.RestaurantGroups.Add(hidden.RestaurantGroup);
        var removed = await f.Db.Restaurants.SingleAsync(row => row.Id == 2003);
        removed.IsDeleted = true;
        removed.RestaurantGroup = new RestaurantGroup { Id = 3003, Name = "Deleted only" };
        f.Db.RestaurantGroups.Add(removed.RestaurantGroup);
        await f.Db.SaveChangesAsync();
        var brands = await f.Service.GetPublicRestaurantGroupsAsync();
        Assert.Equal(3001, Assert.Single(brands).Id);
        Assert.Equal(4, (await f.ListAsync()).TotalCount);
    }

    [Fact]
    public async Task ExcessivePageCannotOverflowBackToTheFirstPage()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        foreach (var filter in new[] { new PublicRestaurantCatalogFilter(), new PublicRestaurantCatalogFilter(OpenNow: true) })
        {
            var list = await f.ListAsync(filter, page: int.MaxValue, size: 100);
            Assert.Empty(list.Items);
            Assert.Equal(filter.OpenNow ? 4 : 5, list.TotalCount);
        }
    }

    [Fact]
    public async Task RemovedBrandCannotRemainASelectableFilterThroughItsOldForeignKey()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var brand = await f.Db.RestaurantGroups.SingleAsync(row => row.Id == 3001);
        brand.IsDeleted = true;
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        Assert.Empty(await f.Service.GetPublicRestaurantGroupsAsync());
        Assert.Empty((await f.ListAsync(new(RestaurantGroupId: 3001))).Items);
        Assert.Equal(5, (await f.ListAsync()).TotalCount);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void InvalidMaximumHasCentralLocalizedMessage(string language)
    {
        var messages = new ECafe.Application.Services.Localization.TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        Assert.False(string.IsNullOrWhiteSpace(messages["api.error.CatalogDepositAmountInvalid"]));
    }
}
