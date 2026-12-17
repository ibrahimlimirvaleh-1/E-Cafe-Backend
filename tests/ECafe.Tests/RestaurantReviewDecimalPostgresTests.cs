using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task RestaurantReviewDecimalDatabaseNeverRoundsExtraPrecisionOrAcceptsOutOfRange()
    {
        await using var database = await Database.CreateAsync(1);
        await using var f = new RestaurantReviewFixture(database.Context()); await f.SeedAsync();
        var saved = await f.Service.CreateAsync(RestaurantId, Create() with { Rating = 3.4m }, default); f.Actor();
        var precision = await Assert.ThrowsAsync<PostgresException>(() => f.Db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE review.reviews SET \"Rating\"={3.45m} WHERE \"Id\"={saved.ReviewId}"));
        Assert.Equal("23514", precision.SqlState); Assert.Equal("review_rating_increment", precision.ConstraintName);
        var range = await Assert.ThrowsAsync<PostgresException>(() => f.Db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE review.reviews SET \"Rating\"={5.1m} WHERE \"Id\"={saved.ReviewId}"));
        Assert.Equal("23514", range.SqlState); Assert.Equal("review_rating_range", range.ConstraintName);
        Assert.Equal(3.4m, (await f.Db.Reviews.SingleAsync()).Rating);
        await f.Service.EditAsync(RestaurantId, saved.ReviewId, new(Guid.NewGuid(), 1, 3.7m, "Decimal edit"), default); f.Actor();
        Assert.Equal(3.7m, Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Rating);
        Assert.Equal(3.7m, (await f.Service.PublicPageAsync(RestaurantId, null, default)).Summary.Average);
    }

    [StockPostgresFact]
    public async Task RestaurantReviewDecimalMigrationPreservesIntegerReviewsRepliesLikesAndReceipts()
    {
        await using var database = await Database.CreateAsync(1);
        await using var f = new RestaurantReviewFixture(database.Context()); await f.SeedAsync();
        var request = Create() with { Rating = 4m, Comment = "Keep this review" };
        var receipt = await f.Service.CreateAsync(RestaurantId, request, default);
        f.Actor(Other); await f.Service.LikeAsync(RestaurantId, receipt.ReviewId, new(Guid.NewGuid(), 0, true), default);
        f.Actor(Manager); await f.Service.ReplyAsync(RestaurantId, receipt.ReviewId, new(Guid.NewGuid(), 0, "Keep reply"), default);
        f.Db.Reviews.Add(new Review { UserId = Customer, RestaurantId = RestaurantId, Rating = 6, Comment = "Unproven legacy" });
        await f.Db.SaveChangesAsync(); f.Actor();
        var migration = new ReviewDecimalRatings { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = f.Db.GetService<IMigrationsSqlGenerator>();
        await using (var transaction = await f.Db.Database.BeginTransactionAsync())
        {
            foreach (var command in generator.Generate(migration.DownOperations, f.Db.Model)) await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
            Assert.Equal("integer", await f.Db.Database.SqlQueryRaw<string>("SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_schema='review' AND table_name='reviews' AND column_name='Rating'").SingleAsync());
            foreach (var command in generator.Generate(migration.UpOperations, f.Db.Model)) await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
            await transaction.CommitAsync();
        }
        f.Actor();
        var review = await f.Db.Reviews.SingleAsync(row => row.Id == receipt.ReviewId);
        Assert.Equal(4m, review.Rating); Assert.Equal("Keep this review", review.Comment);
        Assert.Equal(6m, (await f.Db.Reviews.SingleAsync(row => row.TableSessionId == null)).Rating);
        var visible = Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Equal(1, visible.LikeCount); Assert.Equal("Keep reply", visible.Reply!.Body);
        Assert.Equal(receipt, await f.Service.CreateAsync(RestaurantId, request with { Rating = 4.00m }, default));
        Assert.Equal(3, await f.Db.ReviewOperations.CountAsync()); Assert.False(f.Db.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task RestaurantReviewDecimalDowngradeRejectsFractionBeforeChangingSchemaOrData()
    {
        await using var database = await Database.CreateAsync(1);
        await using var f = new RestaurantReviewFixture(database.Context()); await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, Create() with { Rating = 3.4m }, default); f.Actor();
        var migration = new ReviewDecimalRatings { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var first = f.Db.GetService<IMigrationsSqlGenerator>().Generate(migration.DownOperations, f.Db.Model).First();
        await using (var transaction = await f.Db.Database.BeginTransactionAsync())
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => f.Db.Database.ExecuteSqlRawAsync(first.CommandText));
            Assert.Equal("P0001", error.SqlState); await transaction.RollbackAsync();
        }
        Assert.Equal(3.4m, (await f.Db.Reviews.SingleAsync()).Rating);
        Assert.Equal("numeric", await f.Db.Database.SqlQueryRaw<string>("SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_schema='review' AND table_name='reviews' AND column_name='Rating'").SingleAsync());
        var guard = await Assert.ThrowsAsync<PostgresException>(() => f.Db.Database.ExecuteSqlRawAsync("UPDATE review.reviews SET \"Rating\"=3.45"));
        Assert.Equal("review_rating_increment", guard.ConstraintName);
        Assert.Single(await f.Db.ReviewOperations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task RestaurantReviewDecimalParallelIntentsKeepOneVisitAndScaleEquivalentRecovery()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = new RestaurantReviewFixture(database.Context())) await seed.SeedAsync();
        var requests = new[] { Create() with { Rating = 3.4m }, Create() with { Rating = 3.7m } };
        var errors = await Task.WhenAll(requests.Select(async request =>
        {
            await using var f = new RestaurantReviewFixture(database.Context());
            return await Record.ExceptionAsync(() => f.Service.CreateAsync(RestaurantId, request, default));
        }));
        Assert.Single(errors, error => error is null);
        Assert.Equal(ErrorCode.ReviewAlreadyExists, Assert.IsType<BusinessRuleException>(Assert.Single(errors, error => error is not null)).Code);
        await using var read = new RestaurantReviewFixture(database.Context());
        var row = await read.Db.Reviews.SingleAsync(); Assert.Contains(row.Rating, new[] { 3.4m, 3.7m });
        var request = requests[Array.FindIndex(errors, error => error is null)];
        var receipt = await read.Service.CreateAsync(RestaurantId, request with { Rating = request.Rating * 1.00m }, default);
        Assert.Equal(row.Id, receipt.ReviewId); Assert.Single(await read.Db.ReviewOperations.ToListAsync());
    }
}
