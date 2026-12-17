using System.Text.Json;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;

namespace ECafe.Tests;

public sealed class RestaurantReviewTests
{
    [Fact]
    public async Task CompletedServiceCreatesTextlessRatingAndPublicShapeContainsNoPrivateIdentifiers()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        Assert.Equal("Eligible", Assert.Single((await f.Service.CustomerAsync(RestaurantId, null, default)).Visits.Items).EligibilityCode);
        var receipt = await f.Service.CreateAsync(RestaurantId, Create(), default);
        var page = await f.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Equal(5m, page.Summary.Average); Assert.Equal(1, page.Summary.Count);
        var item = Assert.Single(page.Items); Assert.Null(item.Comment); Assert.Equal("First" + Customer, item.AuthorName);
        var json = JsonSerializer.Serialize(page);
        foreach (var forbidden in new[] { "PRIVATE_SURNAME", "@example.test", "private-", "UserId", "VisitId", "SessionId", "ReservationId", "Restricted" })
            Assert.DoesNotContain(forbidden, json);
        Assert.Equal(receipt.ReviewId, item.Id);
        Assert.Empty(await f.Db.Payments.ToListAsync()); Assert.Empty(await f.Db.InventoryMovements.ToListAsync());
        Assert.Empty(await f.Db.OutboxEvents.ToListAsync());
    }

    [Theory]
    [InlineData("open")]
    [InlineData("no-service")]
    [InlineData("cancelled")]
    [InlineData("closed-order-only")]
    [InlineData("cancelled-lines")]
    [InlineData("unlinked")]
    public async Task MereBookingOrClosedTimestampDoesNotGrantReviewRights(string scenario)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var session = await f.Db.TableSessions.Include(row => row.Orders).ThenInclude(row => row.OrderItems).SingleAsync();
        var order = session.Orders.Single();
        if (scenario == "open") { session.StatusId = 7001; session.ClosedAt = null; }
        if (scenario == "no-service") order.ServedAt = null;
        if (scenario == "cancelled") order.StatusId = 2007;
        if (scenario == "closed-order-only") { order.StatusId = 2006; order.ClosedAt = DateTime.UtcNow; order.ServedAt = null; }
        if (scenario == "cancelled-lines") order.OrderItems.Single().CancelledQuantity = 1;
        if (scenario == "unlinked") session.CustomerUserId = null;
        await f.Db.SaveChangesAsync(); f.Actor();
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.CreateAsync(RestaurantId, Create(), default));
        Assert.Empty(await f.Db.Reviews.ToListAsync()); Assert.Empty(await f.Db.ReviewOperations.ToListAsync());
    }

    [Fact]
    public async Task UUIDReplayCannotRecreateDeletedReviewButANewIntentCanUseTheSameVisit()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var request = Create(); var saved = await f.Service.CreateAsync(RestaurantId, request, default);
        Assert.Equal(saved, await f.Service.CreateAsync(RestaurantId, request, default));
        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId, request with { Rating = 2 }, default));
        Assert.Equal(ErrorCode.ReviewRequestConflict, conflict.Code); f.Actor();
        await f.Service.DeleteAsync(RestaurantId, saved.ReviewId, new(Guid.NewGuid(), 1), default); f.Actor();
        Assert.Equal(saved, await f.Service.CreateAsync(RestaurantId, request, default));
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        var next = await f.Service.CreateAsync(RestaurantId, Create() with { ExpectedVersion = 2 }, default);
        Assert.NotEqual(saved.ReviewId, next.ReviewId);
        Assert.Equal(2, await f.Db.Reviews.IgnoreQueryFilters().CountAsync());
        Assert.Single(await f.Db.Reviews.ToListAsync());
    }

    [Fact]
    public async Task LikeAndManagerReplySurviveAuthorEditButNotDeleteRecreation()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var first = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor(Other);
        var like = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        var applied = await f.Service.LikeAsync(RestaurantId, first.ReviewId, like, default);
        Assert.Equal(applied, await f.Service.LikeAsync(RestaurantId, first.ReviewId, like, default));
        f.Actor(Manager); await f.Service.ReplyAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 0, "Restaurant reply"), default);
        f.Actor(); await f.Service.EditAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 1, 2, "Changed"), default);
        var item = Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Equal(1, item.LikeCount); Assert.Equal("Restaurant reply", item.Reply!.Body); Assert.NotNull(item.EditedAt);
        Assert.Equal(2m, (await f.Service.PublicPageAsync(RestaurantId, null, default)).Summary.Average);
        f.Actor(); await f.Service.DeleteAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 2), default); f.Actor();
        await f.Service.CreateAsync(RestaurantId, Create() with { ExpectedVersion = 3 }, default);
        item = Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Equal(0, item.LikeCount); Assert.Null(item.Reply);
    }

    [Fact]
    public async Task HideEditDeleteRecreateCannotBypassVisitModerationAndOnlyAdminRestores()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var first = await f.Service.CreateAsync(RestaurantId, Create() with { Comment = "PRIVATE_HIDDEN_TEXT" }, default);
        f.Actor(Manager); await f.Service.ReportAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), "Contains personal data"), default);
        Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        f.Actor(Admin); await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 1, true, "Personal data"), default);
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Equal(0, (await f.Service.PublicPageAsync(RestaurantId, null, default)).Summary.Count);
        f.Actor(Manager); Assert.Empty((await f.Service.ManagerAsync(RestaurantId, null, default)).Items);
        await Assert.ThrowsAnyAsync<BaseException>(() => f.Service.ReplyAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 0, "Reply"), default));
        f.Actor(); var own = Assert.Single((await f.Service.CustomerAsync(RestaurantId, null, default)).Visits.Items);
        Assert.Equal("AwaitingAdminReview", own.Review!.Visibility);
        await f.Service.EditAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 2, 4, "Edited hidden"), default); f.Actor();
        await f.Service.DeleteAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 3), default); f.Actor();
        var next = await f.Service.CreateAsync(RestaurantId, Create() with { ExpectedVersion = 4, Comment = "New hidden ID" }, default);
        Assert.NotEqual(first.ReviewId, next.ReviewId);
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        f.Actor(Admin); var admin = Assert.Single((await f.Service.AdminAsync(RestaurantId, null, default)).Items);
        Assert.Equal(1, admin.ReportCount);
        Assert.Single((await f.Service.ReportsAsync(VisitId, null, default)).Items);
        await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 5, false, "Reviewed correction"), default);
        Assert.Equal(next.ReviewId, Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Id);
        Assert.Equal(2, (await f.Service.HistoryAsync(VisitId, null, default)).Items.Count);
    }

    [Fact]
    public async Task RestoreDoesNotResurrectAnAuthorDeletedReview()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var first = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor(Admin);
        await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 1, true, "Private data"), default); f.Actor();
        await f.Service.DeleteAsync(RestaurantId, first.ReviewId, new(Guid.NewGuid(), 2), default); f.Actor(Admin);
        await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 3, false, "Resolved"), default);
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
    }

    [Fact]
    public async Task DifferentVisitGetsAnotherReviewAndGlobalSummaryIsNotPageAverage()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create(), default);
        for (var index = 1; index <= 20; index++)
        { await f.VisitAsync(VisitId + index); f.Actor(); await f.Service.CreateAsync(RestaurantId, Create() with { VisitId = VisitId + index, Rating = 1 }, default); }
        var page = await f.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Equal(21, page.Summary.Count); Assert.Equal(1.2m, page.Summary.Average); Assert.Equal(20, page.Items.Count);
        var last = await f.Service.PublicPageAsync(RestaurantId, page.NextBeforeId, default);
        Assert.Single(last.Items); Assert.Null(last.NextBeforeId); Assert.Equal(page.Summary, last.Summary);
    }

    [Fact]
    public async Task StaleAuthorReactionAndReplyVersionsCannotSilentlyOverwrite()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        var created = await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor();
        await f.Service.EditAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1, 4, "Latest"), default); f.Actor();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.EditAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 1, 1, "Stale"), default));
        Assert.Equal(ErrorCode.ReviewChanged, error.Code);
        f.Actor(Other); await f.Service.LikeAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, true), default); f.Actor(Other);
        error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.LikeAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, false), default));
        Assert.Equal(ErrorCode.ReviewChanged, error.Code);
        f.Actor(Manager); await f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, "Latest reply"), default); f.Actor(Manager);
        error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.ReplyAsync(RestaurantId, created.ReviewId, new(Guid.NewGuid(), 0, "Stale reply"), default));
        Assert.Equal(ErrorCode.ReviewChanged, error.Code);
        Assert.Equal("Latest", Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Comment);
    }

    [Fact]
    public async Task NoRatingsMeansNullAndLegacyOrCorruptVisitRowsCannotContribute()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        f.Db.Reviews.Add(new Review { UserId = Customer, RestaurantId = RestaurantId, Rating = 5, Comment = "Legacy unproven" });
        await f.Db.SaveChangesAsync(); f.Actor();
        var page = await f.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Empty(page.Items); Assert.Null(page.Summary.Average); Assert.Equal(0, page.Summary.Count);
        Assert.Empty(await f.Summary.GetAsync([RestaurantId], default));
    }

    [Fact]
    public async Task ActualProfileAndCatalogUseVisibleReviewTotalsRatherThanLegacyRatingColumns()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor();
        var catalog = new PublicRestaurantCatalogFixture(f.Db);
        var profile = await catalog.Service.GetPublicRestaurantProfileAsync(RestaurantId);
        Assert.Equal(5m, profile.Restaurant.RatingAverage); Assert.Equal(1, profile.Restaurant.RatingCount);
        var page = await catalog.ListAsync();
        Assert.Equal(5m, page.Items.Single(row => row.Id == RestaurantId).RatingAverage);
        Assert.Null(page.Items.Single(row => row.Id == RestaurantId + 1).RatingAverage);
        Assert.Equal(0, page.Items.Single(row => row.Id == RestaurantId + 1).RatingCount);
        f.Actor(Admin); await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 1, true, "Private information"), default);
        profile = await catalog.Service.GetPublicRestaurantProfileAsync(RestaurantId);
        Assert.Null(profile.Restaurant.RatingAverage); Assert.Equal(0, profile.Restaurant.RatingCount);
        Assert.Null((await catalog.ListAsync()).Items.Single(row => row.Id == RestaurantId).RatingAverage);
    }

    [Theory]
    [InlineData(0)] [InlineData(6)] [InlineData(-1)]
    public async Task InvalidStarsNeverSave(int rating)
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId, Create() with { Rating = rating }, default));
        Assert.Empty(await f.Db.Reviews.ToListAsync());
    }

    [Fact]
    public async Task ReceiptAndVisitRestrictionHistoryCannotBeChangedOrDeletedThroughEfSaveOverloads()
    {
        await using var f = new RestaurantReviewFixture(); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor();
        var operation = await f.Db.ReviewOperations.SingleAsync(); operation.Kind = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync(true)); f.Actor();
        var state = await f.Db.ReviewVisits.SingleAsync(); f.Db.ReviewVisits.Remove(state);
        Assert.Throws<InvalidOperationException>(() => f.Db.SaveChanges()); f.Actor();
        state = await f.Db.ReviewVisits.SingleAsync(); state.IsRestricted = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync()); f.Actor();
        var review = await f.Db.Reviews.SingleAsync(); review.UserId = Other;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
    }

    /// <summary>Hər test üçün yeni niyyət açarı ilə müştərinin həmin ziyarətinin ilk qiymətini qurur.</summary>
    internal static ReviewWriteRequest Create() => new(Guid.NewGuid(), VisitId, 0, 5, null);
}
