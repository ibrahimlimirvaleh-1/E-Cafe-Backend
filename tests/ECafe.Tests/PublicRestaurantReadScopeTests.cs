using ECafe.Application.Repositories.Restaurant;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Repositories.Restaurant;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed class PublicRestaurantReadScopeTests
{
    [Fact]
    public async Task PublicEndpointsPreserveTheirContractWithoutLoadingUnrelatedRelationsOrClosedHistory()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        f.Db.Categories.Add(new() { Id = 9001, RestaurantId = 2001, Name = "Menu", Slug = "menu", IsActive = true,
            Items = [new() { Id = 9001, RestaurantId = 2001, Name = "Available", StatusId = 5001, BasePrice = 12.01m, IsActive = true, IsAvailable = true },
                new() { Id = 9002, RestaurantId = 2001, Name = "Unavailable", StatusId = 5001, IsActive = true }] });
        f.Db.Tables.Add(new() { Id = 9001, RestaurantId = 2001, TableNo = 1, Capacity = 2, IsActive = true,
            TableSessions = [new() { RestaurantId = 2001, StatusId = StatusIds.TableSession(TableSessionStatus.Open) },
                new() { RestaurantId = 2001, StatusId = StatusIds.TableSession(TableSessionStatus.Closed), ClosedAt = DateTime.UtcNow }] });
        await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        var repository = new RestaurantRepository(f.Db);
        var menu = await repository.GetPublicRestaurantInfoAsync(2001, PublicRestaurantReadScope.Menu);
        Assert.Empty(menu!.Tables);
        Assert.Empty(menu.UserRestaurants);
        Assert.Equal("Available", Assert.Single(Assert.Single(menu.Categories).Items).Name);
        var tables = await repository.GetPublicRestaurantInfoAsync(2001, PublicRestaurantReadScope.Tables);
        Assert.Empty(tables!.Categories);
        Assert.Single(Assert.Single(tables.Tables).TableSessions);
        Assert.False(Assert.Single(await f.Service.GetPublicRestaurantTablesAsync(2001)).IsEmpty);
        var profile = await f.Service.GetPublicRestaurantProfileAsync(2001);
        Assert.Equal(12.01m, Assert.Single(Assert.Single(profile.Menu).Items).BasePrice);
        Assert.False(Assert.Single(profile.Tables).IsEmpty);
        Assert.Empty(f.Db.ChangeTracker.Entries());
        Assert.Null(await repository.GetPublicRestaurantInfoAsync(2006, PublicRestaurantReadScope.Menu));
        Assert.Null(await repository.GetPublicRestaurantInfoAsync(2007, PublicRestaurantReadScope.Tables));
    }
}
