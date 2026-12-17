using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewTests;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task RestaurantReviewMigrationPreservesLegacyRowsAndRejectsLossyDowngradeAfterUsage()
    {
        await using var database = await Database.CreateAsync(1);
        await using var f = new RestaurantReviewFixture(database.Context()); await f.SeedAsync();
        f.Db.Reviews.Add(new Review { UserId = Customer, RestaurantId = RestaurantId, Rating = 4, Comment = "Legacy preserved" });
        await f.Db.SaveChangesAsync(); f.Actor();
        var migration = new RestaurantVisitReviews146 { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = f.Db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, f.Db.Model)) await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, f.Db.Model)) await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
        var legacy = await f.Db.Reviews.SingleAsync(); Assert.Null(legacy.TableSessionId); Assert.Equal("Legacy preserved", legacy.Comment);
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.False(f.Db.Database.HasPendingModelChanges());
        await f.Service.CreateAsync(RestaurantId, Create(), default); f.Actor();
        var firstDown = generator.Generate(migration.DownOperations, f.Db.Model).First();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => f.Db.Database.ExecuteSqlRawAsync(firstDown.CommandText));
        Assert.Equal("P0001", error.SqlState);
        Assert.Equal(2, await f.Db.Reviews.CountAsync()); Assert.Single(await f.Db.ReviewOperations.ToListAsync());
        Assert.True(await f.Db.Users.AnyAsync(row => row.Id == Customer));
    }

    [StockPostgresFact]
    public async Task RestaurantReviewRechecksLiveAuthorizationAfterWaitingForUserLock()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = new RestaurantReviewFixture(database.Context())) await seed.SeedAsync();
        await using var blocker = database.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM auth.users WHERE id = {Customer} FOR UPDATE");
        await using var f = new RestaurantReviewFixture(database.Context());
        var pending = f.Service.CreateAsync(RestaurantId, Create(), default);
        await Task.Delay(200); Assert.False(pending.IsCompleted);
        (await blocker.Users.SingleAsync(row => row.Id == Customer)).SessionVersion++;
        await blocker.SaveChangesAsync(); await transaction.CommitAsync();
        var error = await Assert.ThrowsAnyAsync<BaseException>(() => pending);
        Assert.Contains(error.Code, new[] { ErrorCode.AccessDenied, ErrorCode.SessionInvalid });
        await using var read = database.Context(); Assert.Empty(await read.Reviews.ToListAsync()); Assert.Empty(await read.ReviewOperations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task RestaurantReviewCustomerReadProjectsEligibilityWithoutMaterializingOrderGraphs()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = new RestaurantReviewFixture(database.Context())) await seed.SeedAsync();
        var probe = new PublicReadProbe();
        await using var f = new RestaurantReviewFixture(database.Context(probe: probe));
        Assert.True(Assert.Single((await f.Service.CustomerAsync(RestaurantId, null, default)).Visits.Items).CanCreate);
        Assert.Equal(0, probe.Entities.GetValueOrDefault(nameof(Order))); Assert.Equal(0, probe.Entities.GetValueOrDefault(nameof(OrderItem)));
    }
}
