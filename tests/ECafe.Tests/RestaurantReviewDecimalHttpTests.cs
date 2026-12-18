using System.Net;
using System.Net.Http.Json;
using ECafe.Application.DTOs.RestaurantReviews;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewHttpTests;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed class RestaurantReviewDecimalHttpTests
{
    private const string Root = "/api/v1/restaurants/8301/reviews";

    [Fact]
    public async Task HttpDecimalCreateEditAndReceiptRecoveryKeepNumericPrecision()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient(); Authenticate(client, Customer, 5);
        var request = Create() with { Rating = 3.4m };
        using var created = await client.PostAsJsonAsync(Root, request); Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var receipt = (await created.Content.ReadFromJsonAsync<ReviewOperationReceipt>())!;
        using var edited = await client.PutAsJsonAsync(Root + "/" + receipt.ReviewId, new ReviewEditRequest(Guid.NewGuid(), 1, 3.7m, "Changed"));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var page = (await client.GetFromJsonAsync<PublicReviewPage>("/api/v1/public/restaurants/8301/reviews"))!;
        Assert.Equal(3.7m, Assert.Single(page.Items).Rating); Assert.Equal(3.7m, page.Summary.Average);
        Assert.Equal(receipt, await client.GetFromJsonAsync<ReviewOperationReceipt>(Root + "/operations/" + request.RequestId));
        using var invalid = await client.PutAsJsonAsync(Root + "/" + receipt.ReviewId, new ReviewEditRequest(Guid.NewGuid(), 2, 3.45m, null));
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
        Assert.Equal(3.7m, Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>("/api/v1/public/restaurants/8301/reviews"))!.Items).Rating);
    }

    [Fact]
    public async Task DecimalDtoStillRequiresAnExplicitRatingAndVersion()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient(); Authenticate(client, Customer, 5);
        using var missing = await client.PostAsJsonAsync(Root, new { requestId = Guid.NewGuid(), visitId = VisitId, expectedVersion = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var invalid = await client.PostAsJsonAsync(Root, Create() with { Rating = 3.45m });
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
        using var valid = await client.PostAsJsonAsync(Root, Create() with { Rating = 4m });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }
    [Theory]
    [InlineData("3.40000000000000000000000000001")]
    [InlineData("3.39999999999999999999999999999")]
    [InlineData("5.00000000000000000000000000001")]
    [InlineData("0.99999999999999999999999999999")]
    [InlineData("3.40000000000000000000000000001e0")]
    [InlineData("340000000000000000000000000001e-29")]
    [InlineData("1.00000000000000000000000000001e0")]
    [InlineData("4.99999999999999999999999999999")]
    public async Task RawJsonPrecisionMustNotRoundIntoAnAcceptedRating(string rating)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient(); Authenticate(client, Customer, 5);
        using var createBody = new StringContent($"{{\"requestId\":\"{Guid.NewGuid()}\",\"visitId\":{VisitId},\"expectedVersion\":0,\"rating\":{rating}}}", System.Text.Encoding.UTF8, "application/json");
        using var created = await client.PostAsync(Root, createBody);
        Assert.Equal(HttpStatusCode.Conflict, created.StatusCode);
        Assert.Empty(await f.Db.Reviews.ToListAsync()); Assert.Empty(await f.Db.ReviewOperations.ToListAsync());
        using var saved = await client.PostAsJsonAsync(Root, Create() with { Rating = 4m });
        var receipt = (await saved.Content.ReadFromJsonAsync<ReviewOperationReceipt>())!;
        using var editBody = new StringContent($"{{\"requestId\":\"{Guid.NewGuid()}\",\"expectedVersion\":1,\"rating\":{rating}}}", System.Text.Encoding.UTF8, "application/json");
        using var edited = await client.PutAsync(Root + "/" + receipt.ReviewId, editBody);
        Assert.Equal(HttpStatusCode.Conflict, edited.StatusCode);
        Assert.Equal(4m, (await f.Db.Reviews.SingleAsync()).Rating); Assert.Single(await f.Db.ReviewOperations.ToListAsync());
    }
    [Theory]
    [InlineData("1e0", "1")]
    [InlineData("34e-1", "3.4")]
    [InlineData("3400e-3", "3.4")]
    [InlineData("0.34e1", "3.4")]
    [InlineData("3.400000000000000000000000000000", "3.4")]
    [InlineData("340000000000000000000000000000e-29", "3.4")]
    [InlineData("50e-1", "5")]
    [InlineData("4.00e+0000000", "4")]
    public async Task ExactJsonScaleAndExponentKeepNumericValueAndCanonicalReceipt(string rating, string expected)
    {
        var value = decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture);
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient(); Authenticate(client, Customer, 5);
        var request = Create() with { Rating = value };
        using var body = new StringContent($"{{\"requestId\":\"{request.RequestId}\",\"visitId\":{VisitId},\"expectedVersion\":0,\"rating\":{rating}}}", System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(Root, body); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var receipt = (await response.Content.ReadFromJsonAsync<ReviewOperationReceipt>())!;
        using var replay = await client.PostAsJsonAsync(Root, request); Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(receipt, await replay.Content.ReadFromJsonAsync<ReviewOperationReceipt>());
        Assert.Equal(value, (await f.Db.Reviews.SingleAsync()).Rating); Assert.Single(await f.Db.ReviewOperations.ToListAsync());
    }
}
