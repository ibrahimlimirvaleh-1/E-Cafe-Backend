using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed class RestaurantReviewAuthorizationTests
{
    [Theory]
    [InlineData(Manager)] [InlineData(Admin)] [InlineData(Owner)] [InlineData(Waiter)] [InlineData(Kitchen)]
    public async Task NonCustomersCannotCreateOrReactEvenWithCustomerHeader(int actor)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor(actor, 5);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.CreateAsync(RestaurantId, Create(), default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.LikeAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, true), default));
        Assert.Single(await f.Db.Reviews.ToListAsync()); Assert.Empty(await f.Db.ReviewReactions.ToListAsync());
    }

    [Theory]
    [InlineData(Customer)] [InlineData(Owner)] [InlineData(Admin)] [InlineData(Waiter)] [InlineData(Kitchen)]
    public async Task OnlyActualOwnRestaurantManagerCanReplyOrReport(int actor)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor(actor, 3);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, "Wrong role"), default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ReportAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), "Wrong role"), default));
        Assert.Empty(await f.Db.ReviewReplies.ToListAsync()); Assert.Empty(await f.Db.ReviewReports.ToListAsync());
    }

    [Theory]
    [InlineData(Customer)] [InlineData(Owner)] [InlineData(Manager)] [InlineData(Waiter)] [InlineData(Kitchen)]
    public async Task ForgedAdminHeaderDoesNotGrantModeration(int actor)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor(actor, 1);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.AdminAsync(null, null, default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 1, true, "Forged role"), default));
        Assert.False((await f.Db.ReviewVisits.SingleAsync()).IsRestricted);
    }

    [Fact]
    public async Task AuthorsCannotEditOtherCustomersOrCrossRestaurantDataAndCannotLikeThemselves()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default);
        var ownLike = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.LikeAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, true), default));
        Assert.Equal(ErrorCode.ReviewSelfReaction, ownLike.Code); f.Actor(Other);
        Assert.Empty((await f.Service.CustomerAsync(RestaurantId, null, default)).Visits.Items);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.EditAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1, 1, "Foreign"), default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.DeleteAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1), default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.CreateAsync(RestaurantId + 1, Create(), default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ByRequestAsync(RestaurantId, created.RequestId, RestaurantReviewAccess.Customer, default));
        f.Actor(Manager, 3, RestaurantId + 1);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, "Foreign tenant"), default));
    }

    [Fact]
    public async Task ManagerDoesNotOverwriteAnotherManagersActiveReply()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor(Manager);
        await f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, "Original manager"), default); f.Actor(SecondManager);
        Assert.False(Assert.Single((await f.Service.ManagerAsync(RestaurantId, null, default)).Items).CanReply);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1, "Other manager"), default));
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.DeleteReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1), default));
        f.Actor(Manager); await f.Service.DeleteReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1), default); f.Actor(SecondManager);
        Assert.True(Assert.Single((await f.Service.ManagerAsync(RestaurantId, null, default)).Items).CanReply);
        await f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 2, "New reply"), default);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("revoked")]
    [InlineData("inactive")]
    [InlineData("permission")]
    public async Task LiveSessionAndPermissionRevocationAreRechecked(string scenario)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create(), default);
        if (scenario == "version") (await f.Db.Users.SingleAsync(row => row.Id == Customer)).SessionVersion++;
        if (scenario == "revoked") (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == Customer)).RevokedAt = DateTime.UtcNow;
        if (scenario == "inactive") (await f.Db.Users.SingleAsync(row => row.Id == Customer)).IsActive = false;
        if (scenario == "permission")
        {
            var grant = await f.Db.RolePermissions.SingleAsync(row => row.RoleId == 1 && row.PermissionId == 33);
            f.Db.RolePermissions.Remove(grant);
        }
        await f.Db.SaveChangesAsync();
        if (scenario == "permission") { f.Actor(Admin); await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.AdminAsync(null, null, default)); }
        else { f.Actor(); await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.CustomerAsync(RestaurantId, null, default)); }
    }

    [Fact]
    public async Task FullOrPartialRefundDoesNotEraseActualServiceProof()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var session = await f.Db.TableSessions.Include(row => row.Orders).ThenInclude(row => row.OrderItems).SingleAsync();
        session.Payments.Add(new ECafe.Domain.Entities.Payment { Amount = 10, RefundedAt = DateTime.UtcNow, PaymentStatusId = 3004 });
        Assert.Equal("Eligible", RestaurantReviewPolicy.Eligibility(session));
        session.Payments.Single().RefundedAt = null;
        Assert.Equal("Eligible", RestaurantReviewPolicy.Eligibility(session));
    }

    [Fact]
    public async Task CommentBoundAndPlainTextArePreservedWithoutExecutingMarkup()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId, Create() with { Comment = new string('x', 1001) }, default));
        await f.Service.CreateAsync(RestaurantId, Create() with { Comment = " <script>alert('text only')</script> " }, default);
        Assert.Equal("<script>alert('text only')</script>", Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Comment);
    }
}
