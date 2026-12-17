using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed class RestaurantReviewDecimalTests
{
    [Theory]
    [InlineData("1")] [InlineData("1.1")] [InlineData("3.4")] [InlineData("3.7")] [InlineData("4.00")] [InlineData("5.0")]
    public async Task DecimalRatingIsStoredAndProjectedWithoutRounding(string text)
    {
        var rating = decimal.Parse(text, CultureInfo.InvariantCulture);
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create() with { Rating = rating }, default);
        Assert.Equal(rating, Assert.Single(await f.Db.Reviews.ToListAsync()).Rating);
        Assert.Equal(rating, Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Rating);
        Assert.Equal(rating, Assert.Single((await f.Service.CustomerAsync(RestaurantId, null, default)).Visits.Items).Review!.Rating);
        f.Actor(Manager); Assert.Equal(rating, Assert.Single((await f.Service.ManagerAsync(RestaurantId, null, default)).Items).Review.Rating);
        f.Actor(Admin); Assert.Equal(rating, Assert.Single((await f.Service.AdminAsync(RestaurantId, null, default)).Items).Review!.Rating);
    }

    [Theory]
    [InlineData("0.9")] [InlineData("5.1")] [InlineData("3.45")] [InlineData("3.4001")]
    [InlineData("79228162514264337593543950335")]
    public async Task InvalidDecimalRatingNeverCreatesOrEditsAReview(string text)
    {
        var rating = decimal.Parse(text, CultureInfo.InvariantCulture);
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId, Create() with { Rating = rating }, default));
        Assert.Equal(ErrorCode.ReviewInvalid, error.Code); Assert.Empty(await f.Db.Reviews.ToListAsync());
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor();
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.EditAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1, rating, null), default));
        Assert.Equal(5m, (await f.Db.Reviews.SingleAsync()).Rating); Assert.Single(await f.Db.ReviewOperations.ToListAsync());
    }

    [Fact]
    public async Task IntegerReceiptFingerprintAndScaleEquivalentRetriesRemainCompatible()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var request = Create() with { Rating = 4.00m };
        var receipt = await f.Service.CreateAsync(RestaurantId, request, default);
        var oldBody = new { request.RequestId, request.VisitId, request.ExpectedVersion, Rating = 4, request.Comment };
        Assert.Equal(Fingerprint("create", oldBody), (await f.Db.ReviewOperations.SingleAsync()).Fingerprint);
        f.Actor(); Assert.Equal(receipt, await f.Service.CreateAsync(RestaurantId, request with { Rating = 4m }, default));
        var edit = new ReviewEditRequest(Guid.NewGuid(), 1, 4.0m, "Edited");
        var edited = await f.Service.EditAsync(RestaurantId, receipt.ReviewId, edit, default); f.Actor();
        Assert.Equal(Fingerprint("edit", new { reviewId = receipt.ReviewId, edit.ExpectedVersion, Rating = 4, comment = "Edited" }),
            (await f.Db.ReviewOperations.SingleAsync(row => row.RequestId == edit.RequestId)).Fingerprint);
        Assert.Equal(edited, await f.Service.EditAsync(RestaurantId, receipt.ReviewId, edit with { Rating = 4.00m }, default));
        Assert.Equal(2, await f.Db.ReviewOperations.CountAsync());
    }

    [Fact]
    public async Task DecimalEditKeepsReplyAndLikesAndVisibleAverageUsesEveryVisit()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var first = await f.Service.CreateAsync(RestaurantId, Create() with { Rating = 3.4m }, default);
        f.Actor(Other); await f.Service.LikeAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 0, true), default);
        f.Actor(Manager); await f.Service.ReplyAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 0, "Reply"), default);
        f.Actor(); await f.VisitAsync(VisitId + 1); f.Actor();
        await f.Service.CreateAsync(RestaurantId, Create() with { VisitId = VisitId + 1, Rating = 3.7m }, default);
        Assert.Equal(3.6m, (await f.Service.PublicPageAsync(RestaurantId, null, default)).Summary.Average);
        var edit = new ReviewEditRequest(Guid.NewGuid(), 1, 3.70m, "Changed");
        var receipt = await f.Service.EditAsync(RestaurantId, first.ReviewId, edit, default); f.Actor();
        Assert.Equal(receipt, await f.Service.EditAsync(RestaurantId, first.ReviewId, edit with { Rating = 3.7m }, default));
        var page = await f.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Equal(3.7m, page.Summary.Average); Assert.Equal(2, page.Summary.Count);
        var row = page.Items.Single(value => value.Id == first.ReviewId);
        Assert.Equal(3.7m, row.Rating); Assert.Equal(1, row.LikeCount); Assert.Equal("Reply", row.Reply!.Body);
        f.Actor(Admin); await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 2, true, "Private data"), default);
        page = await f.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Equal(1, page.Summary.Count); Assert.Equal(3.7m, page.Summary.Average);
    }

    /// <summary>Əvvəlki int DTO-nun JSON formasını eyni server hash qaydası ilə yoxlayır; receipt-in uyğunluğunu saxta replay ilə əvəz etmir.</summary>
    private static string Fingerprint(string kind, object body)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { restaurantId = RestaurantId, kind, body }))));
}
