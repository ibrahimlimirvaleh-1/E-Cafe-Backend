using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task RestaurantReviewParallelCreateHasOneActiveVisitAndSameIntentRecovery()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = new RestaurantReviewFixture(database.Context())) await seed.SeedAsync();
        var request = Create();
        var receipts = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var f = new RestaurantReviewFixture(database.Context());
            return await f.Service.CreateAsync(RestaurantId, request, default);
        }));
        Assert.Single(receipts.Select(row => row.ReviewId).Distinct());
        var otherIntents = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var f = new RestaurantReviewFixture(database.Context());
            return await Record.ExceptionAsync(() => f.Service.CreateAsync(RestaurantId, Create(), default));
        }));
        Assert.All(otherIntents, error => Assert.Equal(ErrorCode.ReviewAlreadyExists, Assert.IsType<BusinessRuleException>(error).Code));
        await using var check = new RestaurantReviewFixture(database.Context());
        Assert.Single(await check.Db.Reviews.Where(row => row.RestaurantId == RestaurantId).ToListAsync());
        Assert.Single(await check.Db.ReviewOperations.ToListAsync());
        var read = await check.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Equal(1, read.Summary.Count); Assert.Equal(5m, read.Summary.Average);
        var own = await check.Service.CustomerAsync(RestaurantId, null, default);
        Assert.Equal("AlreadyReviewed", Assert.Single(own.Visits.Items).EligibilityCode);
    }

    [StockPostgresFact]
    public async Task RestaurantReviewReceiptFailureRollsBackReviewVisitAndAuditAtomically()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = new RestaurantReviewFixture(database.Context())) await seed.SeedAsync();
        var request = Create();
        await using (var f = new RestaurantReviewFixture(database.Context(probe: new FailingReviewOperationSave())))
            await Assert.ThrowsAsync<DbUpdateException>(() => f.Service.CreateAsync(RestaurantId, request, default));
        await using var verify = new RestaurantReviewFixture(database.Context());
        Assert.Empty(await verify.Db.Reviews.ToListAsync()); Assert.Empty(await verify.Db.ReviewVisits.ToListAsync());
        Assert.Empty(await verify.Db.ReviewOperations.ToListAsync());
        Assert.Empty(await verify.Db.AuditLogs.Where(row => row.EntityName == "RestaurantReview").ToListAsync());
        var retried = await verify.Service.CreateAsync(RestaurantId, request, default);
        Assert.Equal(retried, await verify.Service.ByRequestAsync(RestaurantId, request.RequestId, RestaurantReviewAccess.Customer, default));
    }

    [StockPostgresFact]
    public async Task RestaurantReviewParallelEditAndLikeUseIndependentVersionFences()
    {
        await using var database = await Database.CreateAsync(1);
        int id;
        await using (var seed = new RestaurantReviewFixture(database.Context()))
        {
            await seed.SeedAsync();
            id = (await seed.Service.CreateAsync(RestaurantId, Create(), default)).ReviewId;
            var assignment = await seed.Db.UserRestaurants.SingleAsync(row => row.UserId == Manager);
            assignment.IsActive = false;
            seed.Db.UserRestaurants.Add(new() { UserId = Manager, RestaurantId = RestaurantId + 1, RoleId = assignment.RoleId, IsActive = true });
            await seed.Db.SaveChangesAsync();
        }
        var edits = await Task.WhenAll(Enumerable.Range(0, 4).Select(async index =>
        {
            await using var f = new RestaurantReviewFixture(database.Context());
            return await Record.ExceptionAsync(() => f.Service.EditAsync(RestaurantId, id, new(Guid.NewGuid(), 1, 2 + index % 3, "Edit " + index), default));
        }));
        Assert.Single(edits, error => error is null);
        Assert.All(edits.Where(error => error is not null), error => Assert.Equal(ErrorCode.ReviewChanged, Assert.IsType<BusinessRuleException>(error).Code));
        var like = new ReviewLikeRequest(Guid.NewGuid(), 0, true);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var f = new RestaurantReviewFixture(database.Context()); f.Actor(Manager, 3, RestaurantId + 1);
            await f.Service.LikeAsync(RestaurantId, id, like, default);
        }));
        await using var check = new RestaurantReviewFixture(database.Context());
        Assert.Equal(1, Assert.Single((await check.Service.PublicPageAsync(RestaurantId, null, default)).Items).LikeCount);
        check.Actor(Manager, 3, RestaurantId + 1);
        var reaction = Assert.Single(await check.Service.ReactionsAsync(RestaurantId, [id], default));
        Assert.True(reaction.CanLike); Assert.True(reaction.Liked); Assert.Equal(1, reaction.Version);
        Assert.Equal(like.RequestId, (await check.Service.ByRequestAsync(RestaurantId, like.RequestId, RestaurantReviewAccess.Reaction, default)).RequestId);
        Assert.Empty(await check.Service.ReactionsAsync(RestaurantId + 1, [id], default));
        Assert.Single(await check.Db.ReviewReactions.ToListAsync());
        await check.Service.LikeAsync(RestaurantId, id, new(Guid.NewGuid(), 1, false), default);
        Assert.Equal(0, Assert.Single((await check.Service.PublicPageAsync(RestaurantId, null, default)).Items).LikeCount);
    }

    [StockPostgresFact]
    public async Task RestaurantReviewHiddenRecreationStaysPrivateAcrossRealContextsAndReportsSurvive()
    {
        await using var database = await Database.CreateAsync(1);
        int first;
        await using (var f = new RestaurantReviewFixture(database.Context()))
        { await f.SeedAsync(); first = (await f.Service.CreateAsync(RestaurantId, Create() with { Comment = "Private original" }, default)).ReviewId; }
        await using (var f = new RestaurantReviewFixture(database.Context()))
        { f.Actor(Manager); await f.Service.ReportAsync(RestaurantId, first, new(Guid.NewGuid(), "Personal details"), default); }
        await using (var f = new RestaurantReviewFixture(database.Context()))
        { f.Actor(Admin); await f.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 1, true, "Personal data"), default); }
        await using (var f = new RestaurantReviewFixture(database.Context()))
            await f.Service.DeleteAsync(RestaurantId, first, new(Guid.NewGuid(), 2), default);
        await using (var f = new RestaurantReviewFixture(database.Context()))
            await f.Service.CreateAsync(RestaurantId, Create() with { ExpectedVersion = 3, Comment = "New hidden ID" }, default);
        await using var check = new RestaurantReviewFixture(database.Context());
        Assert.Empty((await check.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Empty(await check.Summary.GetAsync([RestaurantId], default));
        check.Actor(Other);
        Assert.Empty(await check.Service.ReactionsAsync(RestaurantId, [first], default));
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.NotFoundException>(() =>
            check.Service.LikeAsync(RestaurantId, first, new(Guid.NewGuid(), 0, true), default));
        check.Actor(Manager); Assert.Empty((await check.Service.ManagerAsync(RestaurantId, null, default)).Items);
        check.Actor(Admin); Assert.Equal(1, Assert.Single((await check.Service.AdminAsync(RestaurantId, null, default)).Items).ReportCount);
        Assert.Single((await check.Service.ReportsAsync(VisitId, null, default)).Items);
        await check.Service.ModerateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 4, false, "Resolved"), default);
        Assert.Single((await check.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Equal(2, (await check.Service.HistoryAsync(VisitId, null, default)).Items.Count);
    }

    [StockPostgresFact]
    public async Task RestaurantReviewDatabaseConstraintBlocksTwoActiveRowsForOneVisitEvenWithoutServiceLocks()
    {
        await using var database = await Database.CreateAsync(1);
        await using var f = new RestaurantReviewFixture(database.Context()); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor();
        f.Db.Reviews.Add(new Review { UserId = Customer, RestaurantId = RestaurantId, TableSessionId = VisitId, Rating = 1 });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => f.Db.SaveChangesAsync());
        Assert.Equal("23505", Assert.IsType<Npgsql.PostgresException>(error.InnerException).SqlState);
    }
}
