using Xunit;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task PublicRestaurantCatalogSqlUsesGlobalFiltersAndCanonicalEligibleBrands()
    {
        await using var database = await Database.CreateAsync(0);
        await using var f = new PublicRestaurantCatalogFixture(database.Context());
        await f.SeedAsync();
        Assert.Equal(5, (await f.ListAsync()).TotalCount);
        Assert.Equal(2002, Assert.Single((await f.ListAsync(page: 2, size: 1)).Items).Id);
        var first = await f.ListAsync(new(OpenNow: true, MaxDepositAmount: 20), search: "Catalog", size: 1);
        var second = await f.ListAsync(new(OpenNow: true, MaxDepositAmount: 20), search: "Catalog", page: 2, size: 1);
        Assert.Equal(3, first.TotalCount);
        Assert.Equal(3, second.TotalCount);
        Assert.Equal(2001, Assert.Single(first.Items).Id);
        Assert.Equal(2002, Assert.Single(second.Items).Id);
        Assert.Equal(PublicRestaurantCatalogFixture.Today.AddDays(-1), second.Items[0].DepositDate);
        Assert.Equal(3001, Assert.Single(await f.Service.GetPublicRestaurantGroupsAsync()).Id);
        Assert.Equal(1, (await f.ListAsync(new(RestaurantGroupId: 3001, MaxDepositAmount: 20))).TotalCount);
        Assert.Equal(5, (await f.ListAsync(new(DepositFreeOnly: true), date: new(2030, 1, 1), search: "Catalog")).TotalCount);
        (await f.Db.RestaurantGroups.SingleAsync(row => row.Id == 3001)).IsDeleted = true;
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        Assert.Empty(await f.Service.GetPublicRestaurantGroupsAsync());
        Assert.Empty((await f.ListAsync(new(RestaurantGroupId: 3001))).Items);
        Assert.Equal(5, (await f.ListAsync()).TotalCount);
    }
}
