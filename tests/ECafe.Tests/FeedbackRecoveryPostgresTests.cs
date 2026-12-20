using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task FeedbackManagerAssignmentRevokedBeforeCommitRollsBackAllReplyEffects()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int id;
        await using (var setup = fixture.Context()) id = (await Feedback(setup).CreateAsync(FeedbackDraft(), default)).ThreadId;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var translation = new Mock<ITranslationService>();
        translation.Setup(row => row.GetPublishedAsync(It.IsAny<CancellationToken>())).Returns(async () =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return new TranslationBootstrap().Snapshot;
        });
        await using var writing = fixture.Context();
        var reply = Feedback(writing, 1003, 3, 1001, translations: translation.Object).MessageAsync(new("manager", 1001), id,
            new(Guid.NewGuid(), 1, "Must not be committed after revocation"), default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            await using var revoke = fixture.Context();
            (await revoke.UserRestaurants.SingleAsync(row => row.UserId == 1003)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        finally { release.TrySetResult(); }
        await Assert.ThrowsAsync<ForbiddenException>(() => reply);
        await using var read = fixture.Context();
        Assert.Single(await read.FeedbackEntries.ToListAsync());
        Assert.Single(await read.FeedbackOperations.ToListAsync());
        Assert.Equal(2, await read.Notifications.CountAsync(row => row.TypeId == 40));
        Assert.Equal(1, (await read.FeedbackThreads.SingleAsync()).Version);
    }

    [StockPostgresFact]
    public async Task FeedbackOppositePartyWritesOnDifferentThreadsDoNotDeadlockOnNotificationForeignKeys()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int first;
        int second;
        await using (var setup = fixture.Context())
        {
            first = (await Feedback(setup).CreateAsync(FeedbackDraft(), default)).ThreadId;
            second = (await Feedback(setup).CreateAsync(FeedbackDraft(), default)).ThreadId;
        }
        var customerBarrier = new SaveBarrier();
        var managerBarrier = new SaveBarrier();
        await using var customer = fixture.Context(customerBarrier);
        await using var manager = fixture.Context(managerBarrier);
        var customerWrite = Feedback(customer).MessageAsync(new("customer"), first, new(Guid.NewGuid(), 1, "Customer follow-up"), default);
        var managerWrite = Feedback(manager, 1003, 3, 1001).MessageAsync(new("manager", 1001), second, new(Guid.NewGuid(), 1, "Manager follow-up"), default);
        try
        {
            await Task.WhenAll(customerBarrier.Entered.Task, managerBarrier.Entered.Task).WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            customerBarrier.Release.TrySetResult();
            managerBarrier.Release.TrySetResult();
        }
        await Task.WhenAll(customerWrite, managerWrite).WaitAsync(TimeSpan.FromSeconds(15));
        await using var read = fixture.Context();
        Assert.Equal(4, await read.FeedbackEntries.CountAsync());
        Assert.Equal(4, await read.FeedbackOperations.CountAsync());
        Assert.Equal(7, await read.Notifications.CountAsync(row => row.TypeId == 40));
    }

    [StockPostgresFact]
    public async Task FeedbackActorLockStillSerializesRealLogoutAndDeniesOldSessionReadback()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var barrier = new SaveBarrier();
        await using var writing = fixture.Context(barrier);
        var request = FeedbackDraft();
        var create = Feedback(writing).CreateAsync(request, default);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using var auth = fixture.Context();
        var logout = Service(auth).LogoutSessionAsync(new() { RefreshToken = OriginalToken });
        try
        {
            await Task.Delay(100);
            Assert.False(logout.IsCompleted);
        }
        finally { barrier.Release.TrySetResult(); }
        await create;
        await logout;
        await using var read = fixture.Context();
        await Assert.ThrowsAsync<UnauthorizedException>(() => Feedback(read).ByRequestAsync(new("customer"), request.RequestId, default));
        Assert.Single(await read.FeedbackThreads.ToListAsync());
    }

    [StockPostgresFact]
    public async Task FeedbackRequestLookupWaitsForInFlightTransactionInsteadOfReturningFalseMissing()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var request = FeedbackDraft();
        var barrier = new SaveBarrier();
        await using var writing = fixture.Context(barrier);
        var create = Feedback(writing).CreateAsync(request, default);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using var reading = fixture.Context();
        var lookup = Feedback(reading).ByRequestAsync(new("customer"), request.RequestId, default);
        try
        {
            await Task.Delay(100);
            Assert.False(lookup.IsCompleted);
        }
        finally { barrier.Release.TrySetResult(); }
        Assert.Equal(await create, await lookup);
    }

    [StockPostgresFact]
    public async Task FeedbackMessageSameUuidReplayKeepsOneEntryAndReceiptAfterLaterResolution()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int id;
        await using (var db = fixture.Context()) id = (await Feedback(db).CreateAsync(FeedbackDraft(), default)).ThreadId;
        var message = new FeedbackMessageRequest(Guid.NewGuid(), 1, "One reply");
        // Hər duplicate HTTP sorğusuna uyğun ayrıca context/transaction istifadə edir.
        async Task<FeedbackOperationReceipt> Send()
        {
            await using var db = fixture.Context();
            return await Feedback(db, 1003, 3, 1001).MessageAsync(new("manager", 1001), id, message, default);
        }
        var replies = await Task.WhenAll(Task.Run(Send), Task.Run(Send));
        Assert.Equal(replies[0], replies[1]);
        await using var latest = fixture.Context();
        await Feedback(latest, 1004, 3, 1001).ResolveAsync(new("manager", 1001), id, new(Guid.NewGuid(), 2, "Resolved"), default);
        Assert.Equal(replies[0], await Feedback(latest, 1003, 3, 1001).MessageAsync(new("manager", 1001), id, message, default));
        Assert.Equal("resolved", (await Feedback(latest, 1003, 3, 1001).GetAsync(new("manager", 1001), id, default)).Status);
        Assert.Equal(3, await latest.FeedbackEntries.CountAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => Feedback(latest, 1003, 3, 1001).MessageAsync(new("manager", 1001), id, message with { Body = "Changed retry" }, default));
    }

    [StockPostgresFact]
    public async Task FeedbackFreshMigrationRoundtripPreservesExistingDataAndAssignsOnlyTwoExplicitPermissions()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var migration = new CustomerFeedback147();
        foreach (var sql in migration.UpOperations.OfType<SqlOperation>()) await db.Database.ExecuteSqlRawAsync(sql.Sql);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Equal(8, await db.Users.CountAsync());
        Assert.Equal(2, await db.Restaurants.CountAsync());
        var permissions = await db.RolePermissions.Where(row => row.PermissionId == 34 || row.PermissionId == 35)
            .OrderBy(row => row.RoleId).Select(row => new { row.RoleId, row.PermissionId }).ToListAsync();
        Assert.Equal(new[] { 1, 3 }, permissions.Select(row => row.RoleId));
        Assert.Equal(new[] { 35, 34 }, permissions.Select(row => row.PermissionId));
        await Feedback(db).CreateAsync(FeedbackDraft(), default);
        Assert.Single(await db.FeedbackThreads.ToListAsync());
    }

    [StockPostgresFact]
    public async Task FeedbackInactiveRestaurantDoesNotGrantStaffAccessOrNotificationAndOwnerManagerProfileIsExplicit()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var assignment = await db.UserRestaurants.SingleAsync(row => row.UserId == 1006);
        assignment.RoleId = 3;
        await db.SaveChangesAsync();
        Assert.True((await Feedback(db, 1006, 2, 1001, 3).CapabilitiesAsync(new("manager", 1001), default)).CanRead);
        await Assert.ThrowsAsync<ForbiddenException>(() => Feedback(db, 1006, 2, 1001, 2).CapabilitiesAsync(new("manager", 1001), default));
        var created = await Feedback(db).CreateAsync(FeedbackDraft(), default);
        (await db.Restaurants.SingleAsync(row => row.Id == 1001)).IsActive = false;
        await db.SaveChangesAsync();
        await Feedback(db).MessageAsync(new("customer"), created.ThreadId, new(Guid.NewGuid(), 1, "History still accessible"), default);
        Assert.Equal(3, await db.Notifications.CountAsync(row => row.TypeId == 40));
        await Assert.ThrowsAsync<ForbiddenException>(() => Feedback(db, 1003, 3, 1001).GetAsync(new("manager", 1001), created.ThreadId, default));
        await Assert.ThrowsAsync<BadRequestException>(() => Feedback(db).CreateAsync(FeedbackDraft(), default));
    }
}
