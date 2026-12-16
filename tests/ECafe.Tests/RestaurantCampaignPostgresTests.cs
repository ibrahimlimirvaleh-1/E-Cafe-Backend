using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Api.BackgroundServices;
using ECafe.Application.Features.Commands.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repository;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task CampaignAndGenericImagePromotionSerializeBothWinningOrders()
    {
        foreach (var campaignWins in new[] { true, false })
        {
            await using var db = await Database.CreateAsync();
            int fileId;
            await using (var seed = new RestaurantCampaignFixture(db.Context()))
            {
                await seed.SeedAsync();
                fileId = await seed.ImageAsync();
            }
            var barrier = new SaveBarrier();
            await using var winner = new RestaurantCampaignFixture(db.Context(barrier));
            await using var loser = new RestaurantCampaignFixture(db.Context());
            // Hər iki generic oxu hələ sərbəst olan upload-u görür; aşağıda yazı sırasını məcburi qururuq.
            var generic = await (campaignWins ? loser : winner).Files.GetAttachableByIdAsync(fileId);
            Assert.NotNull(generic);
            generic.FileTypeId = (int)ECafe.Domain.Enums.FileTypeCode.MenuItemImage;
            var first = campaignWins
                ? (Task)winner.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default)
                : winner.Db.SaveChangesAsync();
            await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var second = campaignWins
                ? (Task)loser.Db.SaveChangesAsync()
                : loser.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
            try { await Task.Delay(150); Assert.False(second.IsCompleted); }
            finally { barrier.Release.TrySetResult(); }
            await first;
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => second);
            Assert.Equal(ErrorCode.FileNotFoundOrAlreadyAttached, error.Code);
            await using var read = db.Context();
            Assert.Equal(campaignWins ? 8 : 2, (await read.Files.SingleAsync(row => row.Id == fileId)).FileTypeId);
            Assert.Equal(campaignWins ? 1 : 0, await read.RestaurantCampaigns.CountAsync());
        }
    }

    [StockPostgresFact]
    public async Task CampaignBindingRejectsPreviouslyReadGenericImagePromotion()
    {
        await using var db = await Database.CreateAsync();
        int fileId;
        await using (var seed = new RestaurantCampaignFixture(db.Context()))
        {
            await seed.SeedAsync();
            fileId = await seed.ImageAsync();
        }
        await using var legacy = new RestaurantCampaignFixture(db.Context());
        var stale = await legacy.Files.GetAttachableByIdAsync(fileId);
        Assert.NotNull(stale);
        await using var campaign = new RestaurantCampaignFixture(db.Context());
        await campaign.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        // Köhnə generic bağlama oxusu kampaniya commit-indən sonra özəl şəkli ictimailəşdirə bilməz.
        stale.FileTypeId = (int)ECafe.Domain.Enums.FileTypeCode.MenuItemImage;
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => legacy.Db.SaveChangesAsync());
        Assert.Equal(ErrorCode.FileNotFoundOrAlreadyAttached, error.Code);
        await using var read = db.Context();
        Assert.Equal(8, (await read.Files.SingleAsync(row => row.Id == fileId)).FileTypeId);
    }

    [StockPostgresFact]
    public async Task CampaignAttachmentWinningPreventsPendingCleanupAndManualDelete()
    {
        await using var db = await Database.CreateAsync();
        int fileId;
        await using (var seed = new RestaurantCampaignFixture(db.Context()))
        {
            await seed.SeedAsync();
            fileId = await seed.ImageAsync();
        }
        var barrier = new SaveBarrier();
        await using var attach = new RestaurantCampaignFixture(db.Context(barrier));
        var create = attach.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using var cleanup = new RestaurantCampaignFixture(db.Context());
        using var services = new ServiceCollection().AddSingleton<IFileRepository>(cleanup.Files)
            .AddSingleton<IApplicationDbTransactionFactory>(new RestaurantCampaignTestTransactions(cleanup.Db))
            .AddSingleton(cleanup.Storage.Object).BuildServiceProvider();
        var method = typeof(UnattachedFileCleanupService).GetMethod("CleanupFileAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var pendingCleanup = (Task)method.Invoke(null, [services, fileId, DateTime.UtcNow.AddDays(1), CancellationToken.None])!;
        await using var deleting = new RestaurantCampaignFixture(db.Context());
        var policy = new FileAccessPolicy(new HttpContextAccessor { HttpContext = deleting.Http }, Mock.Of<IAuthorizationService>(), deleting.Access);
        var handler = new DeleteFileCommandHandler(deleting.Files, deleting.Storage.Object, policy, new RestaurantCampaignTestTransactions(deleting.Db));
        var pendingDelete = handler.Handle(new DeleteFileCommand { FileId = fileId }, default);
        try
        {
            await Task.Delay(150);
            Assert.False(pendingCleanup.IsCompleted);
            Assert.False(pendingDelete.IsCompleted);
        }
        finally { barrier.Release.TrySetResult(); }
        await create;
        await pendingCleanup;
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => pendingDelete);
        Assert.Equal(ErrorCode.AttachedFileCannotBeDeleted, error.Code);
        cleanup.Storage.Verify(row => row.DeleteFileAsync(It.IsAny<string>()), Times.Never);
        deleting.Storage.Verify(row => row.DeleteFileAsync(It.IsAny<string>()), Times.Never);
        Assert.True(await deleting.Files.IsAttachedAsync(fileId));
    }

    [StockPostgresFact]
    public async Task CampaignManualDeleteWinningCannotLeaveSuccessWithMissingImage()
    {
        await using var db = await Database.CreateAsync();
        int fileId;
        await using (var seed = new RestaurantCampaignFixture(db.Context()))
        {
            await seed.SeedAsync();
            fileId = await seed.ImageAsync();
        }
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var deleting = new RestaurantCampaignFixture(db.Context());
        deleting.Storage.Setup(row => row.DeleteFileAsync(It.IsAny<string>())).Returns(async () =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
        });
        var policy = new FileAccessPolicy(new HttpContextAccessor { HttpContext = deleting.Http }, Mock.Of<IAuthorizationService>(), deleting.Access);
        var handler = new DeleteFileCommandHandler(deleting.Files, deleting.Storage.Object, policy, new RestaurantCampaignTestTransactions(deleting.Db));
        var deletion = handler.Handle(new DeleteFileCommand { FileId = fileId }, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using var attach = new RestaurantCampaignFixture(db.Context());
        var create = attach.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        try
        {
            await Task.Delay(150);
            Assert.False(create.IsCompleted);
        }
        finally { release.TrySetResult(); }
        await deletion;
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => create);
        Assert.Equal(ErrorCode.FileNotFoundOrAlreadyAttached, error.Code);
        Assert.Empty(await attach.Db.RestaurantCampaigns.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignConcurrentCreateReplaysHaveOneRowAndOneAudit()
    {
        await using var db = await Database.CreateAsync();
        await using (var seed = new RestaurantCampaignFixture(db.Context())) await seed.SeedAsync();
        var request = RestaurantCampaignTests.Request();
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var f = new RestaurantCampaignFixture(db.Context());
            return await f.Service.CreateAsync(RestaurantId, request, default);
        }));
        Assert.Single(responses.Select(row => row.Id).Distinct());
        await using var read = db.Context();
        Assert.Single(await read.RestaurantCampaigns.ToListAsync());
        Assert.Single(await read.OutboxEvents.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignParallelEditsRejectStaleVersionWithoutOverwriting()
    {
        await using var db = await Database.CreateAsync();
        ManagerCampaign created;
        await using (var seed = new RestaurantCampaignFixture(db.Context()))
        {
            await seed.SeedAsync();
            created = await seed.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        }
        var errors = await Task.WhenAll(Enumerable.Range(0, 6).Select(async index =>
        {
            await using var f = new RestaurantCampaignFixture(db.Context());
            return await AttemptAsync(() => f.Service.UpdateAsync(RestaurantId, created.Id, new(1, "Edit " + index, "Body", null), default));
        }));
        Assert.Equal(1, errors.Count(error => error is null));
        Assert.All(errors.Where(error => error is not null), error => Assert.Equal(ErrorCode.CampaignChanged, Assert.IsType<BusinessRuleException>(error).Code));
        await using var read = db.Context();
        Assert.Equal(2, (await read.RestaurantCampaigns.SingleAsync()).Version);
        Assert.Equal(2, await read.OutboxEvents.CountAsync());
    }

    [StockPostgresFact]
    public async Task CampaignAuditFailureRollsBackAndSameIntentCanRecover()
    {
        await using var db = await Database.CreateAsync();
        await using (var seed = new RestaurantCampaignFixture(db.Context())) await seed.SeedAsync();
        var audit = new Mock<IAuditLogService>();
        audit.Setup(row => row.RecordRestaurantActionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("Synthetic audit failure"));
        var request = RestaurantCampaignTests.Request();
        await using (var failing = new RestaurantCampaignFixture(db.Context(), audit.Object))
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.Service.CreateAsync(RestaurantId, request, default));
        await using (var read = db.Context()) Assert.Empty(await read.RestaurantCampaigns.ToListAsync());
        await using var retry = new RestaurantCampaignFixture(db.Context());
        Assert.False((await retry.Service.CreateAsync(RestaurantId, request, default)).IsPublished);
    }

    [StockPostgresFact]
    public async Task CampaignFileRowLockAndUniqueBindingRejectDuplicateAttachment()
    {
        await using var db = await Database.CreateAsync();
        int fileId;
        await using (var seed = new RestaurantCampaignFixture(db.Context()))
        {
            await seed.SeedAsync();
            fileId = await seed.ImageAsync();
        }
        var errors = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            await using var f = new RestaurantCampaignFixture(db.Context());
            return await AttemptAsync(() => f.Service.CreateAsync(RestaurantId,
                RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default));
        }));
        Assert.Equal(1, errors.Count(error => error is null));
        Assert.All(errors.Where(error => error is not null), error => Assert.Equal(ErrorCode.FileNotFoundOrAlreadyAttached,
            Assert.IsType<BusinessRuleException>(error).Code));
        await using var read = db.Context();
        Assert.Single(await read.RestaurantCampaigns.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignAuthorizationIsRecheckedAfterUserLockWait()
    {
        await using var db = await Database.CreateAsync();
        await using (var seed = new RestaurantCampaignFixture(db.Context())) await seed.SeedAsync();
        await using var blocker = db.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await blocker.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM auth.users WHERE id = {UserId} FOR UPDATE");
        await using var f = new RestaurantCampaignFixture(db.Context());
        var request = f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request(), default);
        await Task.Delay(200);
        Assert.False(request.IsCompleted);
        var user = await blocker.Users.SingleAsync(row => row.Id == UserId);
        user.SessionVersion++;
        await blocker.SaveChangesAsync();
        await transaction.CommitAsync();
        var error = await Assert.ThrowsAnyAsync<BaseException>(() => request);
        Assert.Equal(ErrorCode.SessionInvalid, error.Code);
        await using var read = db.Context();
        Assert.Empty(await read.RestaurantCampaigns.ToListAsync());
    }

    [StockPostgresFact]
    public async Task CampaignMigrationUpDownOnlyTouchesItsOwnTableAndSnapshotMatchesModel()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        var migration = new AddRestaurantCampaigns { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = db.GetService<IMigrationsSqlGenerator>();
        // Sonrakı tərcümə FK-sını əvvəl geri alır; yalnız bu fixture-in kampaniya cədvəllərini yenidən yaradır.
        var translations = new AddRestaurantCampaignTranslations { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var broadcast = new AddCampaignDiscoveryBroadcast { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        foreach (var command in generator.Generate(broadcast.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(translations.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(translations.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(broadcast.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Empty(await db.RestaurantCampaigns.ToListAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.True(await db.Users.AnyAsync(row => row.Id == 1001));
    }
}
