using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewHttpTests;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed class RestaurantReviewReactionHttpTests
{
    private const string Root = "/api/v1/restaurants/8301/reviews";
    private const string Public = "/api/v1/public/restaurants/8301/reviews";

    [Theory]
    [InlineData(Admin, 1)]
    [InlineData(Owner, 2)]
    [InlineData(Manager, 3)]
    [InlineData(Waiter, 4)]
    [InlineData(Other, 5)]
    [InlineData(Kitchen, 6)]
    public async Task EveryRoleCanLikeOtherRestaurantsAndRecoverOneAccountScopedOperation(int actor, int role)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var review = await f.Service.CreateAsync(RestaurantId, Create(), default);
        var assignment = await f.Db.UserRestaurants.SingleOrDefaultAsync(row => row.UserId == actor);
        if (assignment is not null)
        {
            assignment.IsActive = false;
            f.Db.UserRestaurants.Add(new() { UserId = actor, RestaurantId = RestaurantId + 1, RoleId = role, IsActive = true });
            await f.Db.SaveChangesAsync();
        }
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        Authenticate(client, actor, role);
        client.DefaultRequestHeaders.Remove(RequestHeaderNames.ActiveRestaurantId);
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRestaurantId, "8302");
        var states = Root + "/reactions?reviewIds=" + review.ReviewId;
        using var initial = await client.GetAsync(states);
        Assert.True(initial.Headers.CacheControl!.NoStore);
        var available = Assert.Single((await initial.Content.ReadFromJsonAsync<ReviewReactionView[]>())!);
        Assert.True(available.CanLike);
        Assert.False(available.IsOwn);
        var request = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        var write = Root + "/" + review.ReviewId + "/like";
        using var liked = await client.PutAsJsonAsync(write, request);
        Assert.Equal(HttpStatusCode.OK, liked.StatusCode);
        var receipt = await liked.Content.ReadFromJsonAsync<ReviewOperationReceipt>();
        client.DefaultRequestHeaders.Remove(RequestHeaderNames.ActiveRoleId);
        using var replay = await client.PutAsJsonAsync(write, request);
        Assert.Equal(receipt, await replay.Content.ReadFromJsonAsync<ReviewOperationReceipt>());
        var lookup = Root + "/reactions/operations/" + request.RequestId;
        Assert.Equal(receipt, await client.GetFromJsonAsync<ReviewOperationReceipt>(lookup));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Root + "/reactions/operations/" + review.RequestId)).StatusCode);
        var state = Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(states))!);
        Assert.True(state.Liked);
        Assert.Equal(1, state.LikeCount);
        Assert.Equal(1, state.Version);
        using var stale = await client.PutAsJsonAsync(write, new ReviewLikeRequest(Guid.NewGuid(), 0, false));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var unlike = await client.PutAsJsonAsync(write, new ReviewLikeRequest(Guid.NewGuid(), state.Version, false));
        Assert.Equal(HttpStatusCode.OK, unlike.StatusCode);
        Assert.False((await f.Db.ReviewReactions.SingleAsync()).IsLiked);
        var audits = await f.Db.AuditLogs.Where(row => row.Action == AuditActions.RestaurantReviewReactionChanged).ToArrayAsync();
        Assert.Equal(2, audits.Length);
        Assert.All(audits, row => Assert.Equal(role, row.ActorRoleId));
        Authenticate(client, actor == Other ? Manager : Other, actor == Other ? 3 : 5);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(lookup)).StatusCode);
    }

    [Theory]
    [InlineData(Owner, 2)]
    [InlineData(Manager, 3)]
    [InlineData(Waiter, 4)]
    [InlineData(Kitchen, 6)]
    public async Task TargetRestaurantMembershipBlocksLikeRegardlessOfSelectedProfile(int actor, int role)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var review = await f.Service.CreateAsync(RestaurantId, Create(), default);
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        Authenticate(client, actor, role);
        client.DefaultRequestHeaders.Remove(RequestHeaderNames.ActiveRoleId);
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, "5");
        client.DefaultRequestHeaders.Remove(RequestHeaderNames.ActiveRestaurantId);
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRestaurantId, "8302");
        var state = Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(Root + "/reactions?reviewIds=" + review.ReviewId))!);
        Assert.False(state.CanLike);
        Assert.False(state.IsOwn);
        var request = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        using var response = await client.PutAsJsonAsync(Root + "/" + review.ReviewId + "/like", request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var denied = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("AccessDenied", denied.RootElement.GetProperty("code").GetString());
        using var lookup = await client.GetAsync(Root + "/reactions/operations/" + request.RequestId);
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
        using var missing = JsonDocument.Parse(await lookup.Content.ReadAsStringAsync());
        Assert.Equal("ReviewRequestNotFound", missing.RootElement.GetProperty("code").GetString());
        Assert.Empty(await f.Db.ReviewReactions.ToListAsync());
        Assert.Single(await f.Db.ReviewOperations.ToListAsync());
    }

    [Fact]
    public async Task GuestGetsOnlyPublicCountAndAuthorCannotLikeOwnReview()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var review = await f.Service.CreateAsync(RestaurantId, Create() with { Rating = 4.2m }, default);
        f.Actor(Other);
        await f.Service.LikeAsync(RestaurantId, review.ReviewId, new(Guid.NewGuid(), 0, true), default);
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        var states = Root + "/reactions?reviewIds=" + review.ReviewId;
        var write = Root + "/" + review.ReviewId + "/like";
        var request = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(states)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(write, request)).StatusCode);
        var publicBody = await client.GetStringAsync(Public);
        Assert.DoesNotContain("canLike", publicBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("isOwn", publicBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("userId", publicBody, StringComparison.OrdinalIgnoreCase);
        var page = (await client.GetFromJsonAsync<PublicReviewPage>(Public))!;
        Assert.Equal(1, Assert.Single(page.Items).LikeCount);
        Assert.Equal(4.2m, page.Summary.Average);
        Authenticate(client, Customer, 5);
        var state = Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(states))!);
        Assert.True(state.IsOwn);
        Assert.False(state.CanLike);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(write, request)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Root + "/reactions/operations/" + review.RequestId)).StatusCode);
        Assert.Equal(review, await client.GetFromJsonAsync<ReviewOperationReceipt>(Root + "/operations/" + review.RequestId));
        Assert.Single(await f.Db.ReviewReactions.ToListAsync());
    }

    [Fact]
    public async Task NewAffiliationBlocksNewMutationButPreservesAppliedReceiptAndLegacyLike()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var review = await f.Service.CreateAsync(RestaurantId, Create(), default);
        var assignment = await f.Db.UserRestaurants.SingleAsync(row => row.UserId == Manager);
        assignment.IsActive = false;
        await f.Db.SaveChangesAsync();
        await using var app = await HostAsync(f); using var client = app.GetTestClient();
        Authenticate(client, Manager, 3);
        var states = Root + "/reactions?reviewIds=" + review.ReviewId;
        var write = Root + "/" + review.ReviewId + "/like";
        Assert.True(Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(states))!).CanLike);
        var request = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        using var saved = await client.PutAsJsonAsync(write, request);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var receipt = await saved.Content.ReadFromJsonAsync<ReviewOperationReceipt>();
        assignment.IsActive = true;
        await f.Db.SaveChangesAsync();
        var state = Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(states))!);
        Assert.False(state.CanLike);
        Assert.True(state.Liked);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(write, new ReviewLikeRequest(Guid.NewGuid(), 1, false))).StatusCode);
        Assert.Equal(receipt, await client.GetFromJsonAsync<ReviewOperationReceipt>(Root + "/reactions/operations/" + request.RequestId));
        Assert.True((await f.Db.ReviewReactions.SingleAsync()).IsLiked);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("stale-version")]
    [InlineData("mfa")]
    public async Task ReactionEndpointsKeepSessionAndAdminMfaGuards(string failure)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var review = await f.Service.CreateAsync(RestaurantId, Create(), default);
        if (failure == "revoked")
            (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == Admin)).RevokedAt = DateTime.UtcNow;
        if (failure == "stale-version")
            (await f.Db.Users.SingleAsync(row => row.Id == Admin)).SessionVersion++;
        await f.Db.SaveChangesAsync();
        await using var app = await HostAsync(f, failure != "mfa"); using var client = app.GetTestClient();
        Authenticate(client, Admin, 1);
        var request = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Root + "/reactions?reviewIds=" + review.ReviewId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(Root + "/" + review.ReviewId + "/like", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Root + "/reactions/operations/" + request.RequestId)).StatusCode);
        Assert.Empty(await f.Db.ReviewReactions.ToListAsync());
    }
}
