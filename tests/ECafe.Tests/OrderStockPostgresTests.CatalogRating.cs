using System.Net;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Features.Queries.Restaurant.Public;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Repositories;
using ECafe.Shared.DTOs;
using MediatR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task CatalogRatingUsesUnroundedCanonicalAverageBeforeGlobalCountAndPaging()
    {
        await using var database = await Database.CreateAsync(0);
        await using var f = new PublicRestaurantCatalogFixture(database.Context());
        await f.SeedAsync();
        await f.SeedRatingsAsync();
        Assert.Equal(5, (await f.ListAsync()).TotalCount);
        var half = await f.ListAsync(new(MinimumRating: 4.5m));
        Assert.Equal(1, half.TotalCount);
        Assert.Equal(2001, Assert.Single(half.Items).Id);
        var first = await f.ListAsync(new(MinimumRating: 4m), page: 1, size: 1);
        var second = await f.ListAsync(new(MinimumRating: 4m), page: 2, size: 1);
        var third = await f.ListAsync(new(MinimumRating: 4m), page: 3, size: 1);
        Assert.All(new[] { first, second, third }, page => Assert.Equal(3, page.TotalCount));
        Assert.Equal(new[] { 2001, 2002, 2003 }, new[] { first, second, third }.Select(page => Assert.Single(page.Items).Id));
        Assert.Equal(4.5m, second.Items[0].RatingAverage); // 4.49 yalnız təqdimatda 4.5-dir.
        Assert.Equal(10, second.Items[0].RatingCount);
        Assert.Empty((await f.ListAsync(new(MinimumRating: 4m), page: 4, size: 1)).Items);
        var all = await f.ListAsync();
        var none = Assert.Single(all.Items, row => row.Id == 2004);
        Assert.Null(none.RatingAverage);
        Assert.Equal(0, none.RatingCount);
        var sql = new RestaurantReviewSummary(new BaseRepository<Review>(f.Db))
            .RestaurantIdsAtLeast(f.Db.Restaurants.Select(row => row.Id), 4.5m).ToQueryString();
        Assert.Contains("HAVING", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("avg(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("round(", sql, StringComparison.OrdinalIgnoreCase);
    }

    [StockPostgresFact]
    public async Task CatalogRatingAndFiltersPreserveBrandsInclusiveDepositAndLegacyRequestedDate()
    {
        await using var database = await Database.CreateAsync(0);
        await using var f = new PublicRestaurantCatalogFixture(database.Context());
        await f.SeedAsync();
        await f.SeedRatingsAsync();
        var combined = new PublicRestaurantCatalogFilter(OpenNow: true, MaxDepositAmount: 20m, MinimumRating: 4m);
        var today = await f.ListAsync(combined, search: "Catalog");
        Assert.Equal(new[] { 2001, 2002 }, today.Items.Select(row => row.Id));
        Assert.Equal(2, today.TotalCount);
        Assert.Equal(PublicRestaurantCatalogFixture.Today.AddDays(-1), today.Items[1].DepositDate);
        Assert.Equal(10m, today.Items[1].DepositAmount);
        Assert.Equal(2001, Assert.Single((await f.ListAsync(combined with { RestaurantGroupId = 3001 })).Items).Id);
        Assert.Equal(2001, Assert.Single((await f.ListAsync(combined, date: PublicRestaurantCatalogFixture.Today)).Items).Id);
        Assert.Equal(3, (await f.ListAsync(new(DepositFreeOnly: true, MinimumRating: 4m), date: new(2030, 1, 1))).TotalCount);
        Assert.Equal(2002, Assert.Single((await f.ListAsync(new(MaxDepositAmount: 10m, MinimumRating: 4m))).Items).Id);
        Assert.Empty((await f.ListAsync(new(MaxDepositAmount: 0m, MinimumRating: 4m))).Items);
        Assert.Equal(4, (await f.ListAsync(new(MinimumRating: 3m))).TotalCount);
        Assert.Equal(4, (await f.ListAsync(new(MinimumRating: 3m, MaxDepositAmount: null))).TotalCount);
        Assert.Single(await f.Service.GetPublicRestaurantGroupsAsync());
    }

    [StockPostgresFact]
    public async Task CatalogRatingImmediatelyReflectsModerationEditsDeletionAndDoesNotExposePrivateReviewContent()
    {
        await using var database = await Database.CreateAsync(0);
        await using var f = new PublicRestaurantCatalogFixture(database.Context());
        await f.SeedAsync();
        await f.SeedRatingsAsync();
        Assert.Equal(1, (await f.ListAsync(new(MinimumRating: 4.5m))).TotalCount);
        var hidden = await f.Db.ReviewVisits.SingleAsync(row => row.IsRestricted);
        hidden.IsRestricted = false;
        hidden.Version++;
        await f.Db.SaveChangesAsync();
        Assert.Equal(2, (await f.ListAsync(new(MinimumRating: 4.5m))).TotalCount);
        hidden.IsRestricted = true;
        hidden.Version++;
        await f.Db.SaveChangesAsync();
        Assert.Equal(1, (await f.ListAsync(new(MinimumRating: 4.5m))).TotalCount);
        var row = await f.Db.Reviews.FirstAsync(value => value.RestaurantId == 2001);
        row.Rating = 1m;
        await f.Db.SaveChangesAsync();
        Assert.Empty((await f.ListAsync(new(MinimumRating: 4.5m))).Items);
        row.IsDeleted = true;
        await f.Db.SaveChangesAsync();
        Assert.Equal(1, (await f.ListAsync(new(MinimumRating: 4.5m))).TotalCount);
        var body = JsonSerializer.Serialize(await f.ListAsync());
        Assert.DoesNotContain("PRIVATE_REVIEW_CONTENT", body);
        Assert.DoesNotContain("PRIVATE_SURNAME", body);
        Assert.DoesNotContain("example.test", body);
        Assert.False(f.Db.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task CatalogRatingHttpRunsActualMvcHandlerAndPostgresWithRawThresholdAndLocalToday()
    {
        await using var database = await Database.CreateAsync(0);
        await using var f = new PublicRestaurantCatalogFixture(database.Context());
        await f.SeedAsync();
        await f.SeedRatingsAsync();
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(value => value.Send(It.IsAny<IRequest<PaginatedList<PublicRestaurantListItemDto>>>(), It.IsAny<CancellationToken>()))
            .Returns((IRequest<PaginatedList<PublicRestaurantListItemDto>> request, CancellationToken token) =>
                new GetPublicRestaurantsQueryHandler(f.Service).Handle((GetPublicRestaurantsQuery)request, token));
        await using var app = await PublicRestaurantCatalogHttpTests.HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/v1/public/restaurants?MinimumRating=4.50&OpenNow=true&MaxDepositAmount=20&Search=Catalog&PageSize=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, json.RootElement.GetProperty("totalCount").GetInt32());
        Assert.Equal(2001, Assert.Single(json.RootElement.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        using var second = await client.GetAsync("/api/v1/public/restaurants?MinimumRating=4&PageNumber=2&PageSize=1");
        using var data = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(3, data.RootElement.GetProperty("totalCount").GetInt32());
        var item = Assert.Single(data.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(2002, item.GetProperty("id").GetInt32());
        Assert.Equal("2026-12-14", item.GetProperty("depositDate").GetString());
    }

    [StockPostgresTheory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3.5)]
    [InlineData(4.49)]
    [InlineData(5)]
    public async Task CatalogRatingRejectsUnsupportedThresholdsEvenWhenBypassingMvc(decimal minimum)
    {
        await using var database = await Database.CreateAsync(0);
        await using var f = new PublicRestaurantCatalogFixture(database.Context());
        var error = await Assert.ThrowsAsync<BadRequestException>(() => f.ListAsync(new(MinimumRating: minimum)));
        Assert.Equal(ErrorCode.CatalogRatingInvalid, error.Code);
    }
}
