using System.Net;
using System.Net.Http.Json;
using ECafe.Application.DTOs.RestaurantReviews;
using Microsoft.AspNetCore.TestHost;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;
using static ECafe.Tests.RestaurantReviewHttpTests;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task RestaurantReviewHttpCustomerManagerAndAdminFlowUsesRealPostgresAndSafeProjection()
    {
        await using var database = await Database.CreateAsync(1);
        await using var fixture = new RestaurantReviewFixture(database.Context()); await fixture.SeedAsync();
        await using var app = await HostAsync(fixture); using var client = app.GetTestClient();
        const string root = "/api/v1/restaurants/8301/reviews";
        const string pub = "/api/v1/public/restaurants/8301/reviews";
        Authenticate(client, Customer, 5);
        var request = Create() with { Comment = "Real local HTTP/PG review" };
        using var created = await client.PostAsJsonAsync(root, request);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var receipt = (await created.Content.ReadFromJsonAsync<ReviewOperationReceipt>())!;
        Assert.Equal(receipt, await client.GetFromJsonAsync<ReviewOperationReceipt>(root + "/operations/" + request.RequestId));
        Authenticate(client, Manager, 3);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(root + "/management/" + receipt.ReviewId + "/reply",
            new ReviewReplyRequest(Guid.NewGuid(), 0, "Restaurant reply"))).StatusCode);
        Authenticate(client, Other, 5);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(root + "/" + receipt.ReviewId + "/like",
            new ReviewLikeRequest(Guid.NewGuid(), 0, true))).StatusCode);
        var item = Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>(pub))!.Items);
        Assert.Equal(1, item.LikeCount); Assert.Equal("Restaurant reply", item.Reply!.Body);
        Authenticate(client, Admin, 1);
        const string moderation = "/api/v1/platform/restaurant-reviews/8301/8401";
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(moderation, new ReviewModerationRequest(Guid.NewGuid(), 1, true, "Personal data"))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<PublicReviewPage>(pub))!.Items);
        Authenticate(client, Customer, 5);
        Assert.Equal("AwaitingAdminReview", Assert.Single((await client.GetFromJsonAsync<ReviewCustomerContext>(root + "/me"))!.Visits.Items).Review!.Visibility);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(root + "/" + receipt.ReviewId,
            new ReviewEditRequest(Guid.NewGuid(), 2, 3, "Corrected"))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<PublicReviewPage>(pub))!.Items);
        Authenticate(client, Admin, 1);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(moderation, new ReviewModerationRequest(Guid.NewGuid(), 3, false, "Reviewed correction"))).StatusCode);
        var result = (await client.GetFromJsonAsync<PublicReviewPage>(pub))!;
        Assert.Equal(3m, result.Summary.Average); Assert.Equal(1, result.Summary.Count);
        item = Assert.Single(result.Items); Assert.Equal(1, item.LikeCount); Assert.Equal("Restaurant reply", item.Reply!.Body);
    }
}
