using System.Security.Claims;
using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Services.Feedback;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Feedback;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.FileType;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Moq;
using Npgsql;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task FeedbackNoVisitRequiredAndTwoManagersHaveIndependentUnreadWithReadonlyOversight()
    {
        await using var fixture = await FeedbackFixtureAsync();
        FeedbackOperationReceipt created;
        await using (var db = fixture.Context())
        {
            Assert.Empty(await db.Reservations.ToListAsync());
            Assert.Empty(await db.Orders.ToListAsync());
            created = await Feedback(db).CreateAsync(FeedbackDraft(), default);
            var caps = await Feedback(db).CapabilitiesAsync(new("customer"), default);
            Assert.True(caps.CanCreate);
            Assert.Equal(16384, caps.MaximumRequestBytes);
            Assert.Equal(8, caps.Image!.FileTypeId);
            Assert.DoesNotContain(".pdf", caps.Image.Extensions);
        }
        await using (var db = fixture.Context())
        {
            var first = Feedback(db, 1003, 3, 1001);
            Assert.Equal(1, (await first.GetAsync(new("manager", 1001), created.ThreadId, default)).UnreadCount);
            await first.MarkReadAsync(new("manager", 1001), created.ThreadId, new(1), default);
            Assert.Equal(0, (await first.GetAsync(new("manager", 1001), created.ThreadId, default)).UnreadCount);
            Assert.Equal(1, (await Feedback(db, 1004, 3, 1001).GetAsync(new("manager", 1001), created.ThreadId, default)).UnreadCount);
            var oversight = Feedback(db, 1005, 1);
            var row = await oversight.GetAsync(new("oversight"), created.ThreadId, default);
            Assert.Equal(0, row.UnreadCount);
            Assert.False(row.Capabilities.CanReply || row.Capabilities.CanResolve || row.Capabilities.CanReopen || row.Capabilities.CanMarkRead);
            await Assert.ThrowsAsync<ForbiddenException>(() => oversight.MarkReadAsync(new("oversight"), created.ThreadId, new(1), default));
            await Assert.ThrowsAsync<ForbiddenException>(() => oversight.MessageAsync(new("oversight"), created.ThreadId, new(Guid.NewGuid(), 1, "No substitution"), default));
            await Assert.ThrowsAsync<ForbiddenException>(() => oversight.ResolveAsync(new("oversight"), created.ThreadId, new(Guid.NewGuid(), 1, "No substitution"), default));
            Assert.Equal("new", row.Status);
            Assert.Equal(1, await db.FeedbackReads.CountAsync());
        }
        await using var read = fixture.Context();
        var notifications = await read.Notifications.Where(row => row.TypeId == 40).ToListAsync();
        Assert.Equal(new[] { 1003, 1004 }, notifications.Select(row => row.UserId).Order().ToArray());
        Assert.All(notifications, row =>
        {
            Assert.Equal("FeedbackThread", row.RelatedEntityType);
            Assert.DoesNotContain("Private text", row.Message);
            Assert.Equal("manager", JsonDocument.Parse(row.PayloadJson!).RootElement.GetProperty("feedbackTarget").GetString());
        });
        Assert.Empty(await read.OutboxEvents.ToListAsync());
    }

    [StockPostgresFact]
    public async Task FeedbackConversationKeepsImmutableHistoryAndRequiresExplicitResolutionAndReasonedReopen()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int id;
        await using (var db = fixture.Context()) id = (await Feedback(db).CreateAsync(FeedbackDraft(), default)).ThreadId;
        await using (var db = fixture.Context())
        {
            await Feedback(db).MessageAsync(new("customer"), id, new(Guid.NewGuid(), 1, "More information"), default);
            Assert.Equal("new", (await Feedback(db).GetAsync(new("customer"), id, default)).Status);
        }
        await using (var db = fixture.Context())
        {
            var manager = Feedback(db, 1003, 3, 1001);
            await manager.MessageAsync(new("manager", 1001), id, new(Guid.NewGuid(), 2, "Reply"), default);
            Assert.Equal("active", (await manager.GetAsync(new("manager", 1001), id, default)).Status);
            await Assert.ThrowsAsync<BadRequestException>(() => manager.ResolveAsync(new("manager", 1001), id, new(Guid.NewGuid(), 3, " "), default));
            await manager.ResolveAsync(new("manager", 1001), id, new(Guid.NewGuid(), 3, "Issue explained"), default);
            Assert.Equal("resolved", (await manager.GetAsync(new("manager", 1001), id, default)).Status);
        }
        await using (var db = fixture.Context())
        {
            var customer = Feedback(db);
            Assert.Equal(ErrorCode.FeedbackResolved, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                customer.MessageAsync(new("customer"), id, new(Guid.NewGuid(), 4, "Cannot implicitly reopen"), default))).Code);
            await Assert.ThrowsAsync<ForbiddenException>(() => customer.ResolveAsync(new("customer"), id, new(Guid.NewGuid(), 4, "Not permitted"), default));
            await Assert.ThrowsAsync<BadRequestException>(() => customer.ReopenAsync(id, new(Guid.NewGuid(), 4, " "), default));
            await customer.ReopenAsync(id, new(Guid.NewGuid(), 4, "Still unresolved"), default);
            var info = await customer.GetAsync(new("customer"), id, default);
            Assert.Equal("active", info.Status);
            Assert.Equal(5, info.Version);
            var history = (await customer.EntriesAsync(new("customer"), id, 0, default)).Items;
            Assert.Equal(new[] { "message", "message", "message", "resolution", "reopen" }, history.Select(row => row.Kind));
            Assert.Equal(new[] { true, true, false, false, true }, history.Select(row => row.IsMine));
            var json = JsonSerializer.Serialize(history);
            Assert.DoesNotContain("ActorUserId", json);
            Assert.DoesNotContain("example.test", json);
            Assert.Equal(2, info.UnreadCount);
            await customer.MarkReadAsync(new("customer"), id, new(5), default);
            await customer.MarkReadAsync(new("customer"), id, new(1), default);
            Assert.Equal(0, (await customer.GetAsync(new("customer"), id, default)).UnreadCount);
        }
        await using var read = fixture.Context();
        Assert.Equal(5, await read.AuditLogs.CountAsync(row => row.EntityName == "FeedbackThread"));
        Assert.Equal(5, await read.FeedbackOperations.CountAsync());
        Assert.Equal(8, await read.Notifications.CountAsync(row => row.TypeId == 40));
    }

    [StockPostgresTheory]
    [InlineData(1002, 5)]
    [InlineData(1006, 2)]
    [InlineData(1007, 4)]
    [InlineData(1008, 6)]
    public async Task FeedbackCustomerOwnershipAndUnsupportedRoleWritesStayDenied(int actor, int role)
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var id = (await Feedback(db).CreateAsync(FeedbackDraft(), default)).ThreadId;
        var service = Feedback(db, actor, role);
        if (role == 5)
        {
            await Assert.ThrowsAsync<NotFoundException>(() => service.GetAsync(new("customer"), id, default));
            await Assert.ThrowsAsync<NotFoundException>(() => service.MessageAsync(new("customer"), id, new(Guid.NewGuid(), 1, "foreign"), default));
        }
        else await Assert.ThrowsAsync<ForbiddenException>(() => service.CreateAsync(FeedbackDraft(), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CapabilitiesAsync(new("support"), default));
        Assert.Single(await db.FeedbackEntries.ToListAsync());
    }

    [StockPostgresFact]
    public async Task FeedbackSupportAndOversightCannotBeUsedAsManagerSubstitutionAndScopesStaySeparate()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var created = await Feedback(db).CreateAsync(FeedbackDraft() with { Destination = "support", RestaurantId = null }, default);
        Assert.Equal(1005, Assert.Single(await db.Notifications.Where(row => row.TypeId == 40).ToListAsync()).UserId);
        var admin = Feedback(db, 1005, 1);
        await admin.MessageAsync(new("support"), created.ThreadId, new(Guid.NewGuid(), 1, "Support reply"), default);
        await Assert.ThrowsAsync<NotFoundException>(() => admin.GetAsync(new("oversight"), created.ThreadId, default));
        await Assert.ThrowsAsync<NotFoundException>(() => Feedback(db, 1003, 3, 1001).GetAsync(new("manager", 1001), created.ThreadId, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => Feedback(db, 1005, 1, 1001, 3).CapabilitiesAsync(new("manager", 1001), default));
        var foreign = await Feedback(db).CreateAsync(FeedbackDraft() with { RestaurantId = 2002 }, default);
        await Assert.ThrowsAsync<NotFoundException>(() => Feedback(db, 1003, 3, 1001).GetAsync(new("manager", 1001), foreign.ThreadId, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => Feedback(db, 1003, 3, 2002).CapabilitiesAsync(new("manager", 2002), default));
        Assert.Single((await admin.ListAsync(new("oversight"), null, false, null, default)).Items);
    }

    [StockPostgresFact]
    public async Task FeedbackSameUuidConcurrentCreateAndReadbackReturnOneHistoricalResultWithoutDuplicateDelivery()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var request = FeedbackDraft();
        // Ayrı bağlantılar eyni UUID üçün actor kilidi altında bir dəfə tətbiq olunur.
        async Task<FeedbackOperationReceipt> Create()
        {
            await using var db = fixture.Context();
            return await Feedback(db).CreateAsync(request, default);
        }
        var receipts = await Task.WhenAll(Task.Run(Create), Task.Run(Create));
        Assert.Equal(receipts[0], receipts[1]);
        await using var read = fixture.Context();
        Assert.Equal(receipts[0], await Feedback(read).ByRequestAsync(new("customer"), request.RequestId, default));
        Assert.Single(await read.FeedbackThreads.ToListAsync());
        Assert.Single(await read.FeedbackOperations.ToListAsync());
        Assert.Equal(2, await read.Notifications.CountAsync(row => row.TypeId == 40));
        Assert.Equal(ErrorCode.FeedbackRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() => Feedback(read).CreateAsync(request with { Body = "changed" }, default))).Code);
        await Assert.ThrowsAsync<NotFoundException>(() => Feedback(read, 1002).ByRequestAsync(new("customer"), request.RequestId, default));
        var first = receipts[0];
        await Feedback(read, 1003, 3, 1001).MessageAsync(new("manager", 1001), first.ThreadId, new(Guid.NewGuid(), 1, "reply"), default);
        Assert.Equal(1, (await Feedback(read).ByRequestAsync(new("customer"), request.RequestId, default)).Version);
        Assert.Equal(2, (await Feedback(read).GetAsync(new("customer"), first.ThreadId, default)).Version);
    }

    [StockPostgresFact]
    public async Task FeedbackDifferentManagersReplyAndResolveRaceHasOneVersionWinnerAndAtomicHistory()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int id;
        await using (var setup = fixture.Context()) id = (await Feedback(setup).CreateAsync(FeedbackDraft(), default)).ThreadId;
        // Eyni köhnə versiyanı iki menecer ayrı real transaction-dan göndərir.
        async Task<Exception?> Write(int actor, bool resolve)
        {
            await using var db = fixture.Context();
            var service = Feedback(db, actor, 3, 1001);
            return await AttemptAsync(async () =>
            {
                if (resolve) await service.ResolveAsync(new("manager", 1001), id, new(Guid.NewGuid(), 1, "resolved"), default);
                else await service.MessageAsync(new("manager", 1001), id, new(Guid.NewGuid(), 1, "reply"), default);
            });
        }
        var results = await Task.WhenAll(Task.Run(() => Write(1003, false)), Task.Run(() => Write(1004, true)));
        Assert.Single(results, row => row == null);
        Assert.Equal(ErrorCode.FeedbackChanged, Assert.IsType<BusinessRuleException>(Assert.Single(results, row => row != null)).Code);
        await using var read = fixture.Context();
        Assert.Equal(2, await read.FeedbackEntries.CountAsync());
        Assert.Equal(2, await read.FeedbackOperations.CountAsync());
        Assert.Equal(new[] { 1, 2 }, await read.FeedbackEntries.OrderBy(row => row.Sequence).Select(row => row.Sequence).ToArrayAsync());
        Assert.Equal(3, await read.Notifications.CountAsync(row => row.TypeId == 40));
    }

    [StockPostgresFact]
    public async Task FeedbackNotificationFailureRollsBackThreadEntryReceiptAndAudit()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var translation = new Mock<ITranslationService>();
        translation.Setup(row => row.GetPublishedAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("test-only notification failure"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Feedback(db, translations: translation.Object).CreateAsync(FeedbackDraft(), default));
        await using var read = fixture.Context();
        Assert.Empty(await read.FeedbackThreads.ToListAsync());
        Assert.Empty(await read.FeedbackEntries.ToListAsync());
        Assert.Empty(await read.FeedbackOperations.ToListAsync());
        Assert.Empty(await read.AuditLogs.Where(row => row.EntityName == "FeedbackThread").ToListAsync());
        Assert.Empty(await read.Notifications.Where(row => row.TypeId == 40).ToListAsync());
    }

    [StockPostgresFact]
    public async Task FeedbackHistoryRejectsEfAndRawSqlUpdatesDeletesAndLossyMigrationDown()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int entry;
        await using (var db = fixture.Context())
        {
            foreach (var sql in new CustomerFeedback147().UpOperations.OfType<SqlOperation>()) await db.Database.ExecuteSqlRawAsync(sql.Sql);
            entry = (await Feedback(db).CreateAsync(FeedbackDraft(), default)).EntryId;
        }
        await using (var db = fixture.Context())
        {
            (await db.FeedbackEntries.SingleAsync()).Body = "change";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        await using (var db = fixture.Context())
        {
            db.FeedbackOperations.Remove(await db.FeedbackOperations.SingleAsync());
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges(false));
        }
        await using var raw = fixture.Context();
        await Assert.ThrowsAsync<PostgresException>(() => raw.Database.ExecuteSqlRawAsync("UPDATE feedback.entries SET \"Body\"='change'"));
        await Assert.ThrowsAsync<PostgresException>(() => raw.Database.ExecuteSqlRawAsync("DELETE FROM feedback.entries"));
        await Assert.ThrowsAsync<PostgresException>(() => raw.Database.ExecuteSqlRawAsync("UPDATE feedback.operations SET \"Version\"=9"));
        await Assert.ThrowsAsync<PostgresException>(() => raw.Database.ExecuteSqlRawAsync("DELETE FROM feedback.operations"));
        await Assert.ThrowsAsync<PostgresException>(() => raw.Database.ExecuteSqlRawAsync(new CustomerFeedback147().DownOperations.OfType<SqlOperation>().First().Sql));
        Assert.Equal(entry, (await raw.FeedbackEntries.SingleAsync()).Id);
        Assert.False(raw.Database.HasPendingModelChanges());
    }

    /// <summary>Yeni GUID test bazasında iki müştəri, iki menecer və yalnız support yazan admin qurur; istehsal hesablarına toxunmur.</summary>
    private static async Task<Database> FeedbackFixtureAsync()
    {
        var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        db.Restaurants.Add(new Restaurant { Id = 2002, Name = "Other feedback restaurant", Location = "Baku", Phone = "2002", IsActive = true });
        for (var id = 1002; id <= 1008; id++)
        {
            var role = id switch { 1003 or 1004 => 3, 1005 => 1, 1006 => 2, 1007 => 4, 1008 => 6, _ => 5 };
            db.Users.Add(new User { Id = id, Name = "Synthetic", Surname = "Private", Email = $"feedback{id}@example.test", Phone = id.ToString(),
                Password = "not-a-live-password", RoleId = role, IsActive = true });
            db.UserRefreshTokens.Add(new UserRefreshToken { UserId = id, TokenHash = Hash("feedback-test-" + id), SessionId = Session, ExpiresAt = DateTime.UtcNow.AddDays(1) });
            if (role != 5) db.UserRestaurants.Add(new UserRestaurant { UserId = id, RestaurantId = 1001, RoleId = role == 1 ? 3 : role, IsActive = true });
        }
        foreach (var restaurant in new[] { 1001, 2002 }) db.RestaurantContracts.Add(new RestaurantContract { RestaurantId = restaurant,
            ContractNumber = "feedback-fixture-" + restaurant, StartDate = DateTime.UtcNow.AddDays(-1),
            PaymentPolicyId = (int)ContractPaymentPolicy.OnlineOnly, StatusId = StatusIds.Contract(ContractStatus.Active) });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Gerçək repository/DB və tranzaksiyanı sintetik claims, storage və saytdaxili dispatcher ilə bağlayır.</summary>
    private static CustomerFeedbackManager Feedback(ECafeDbContext db, int actor = 1001, int role = 5, int? restaurant = null,
        int? selectedRole = null, IMinioService? storage = null, ITranslationService? translations = null,
        Microsoft.Extensions.Configuration.IConfiguration? pushConfig = null)
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("userId", actor.ToString()),
            new Claim(ClaimTypes.Role, role.ToString()), new Claim("sessionVersion", "0"), new Claim("sessionId", Session) }, "feedback-test")) };
        context.Request.Headers["X-Active-Role-Id"] = (selectedRole ?? role).ToString();
        if (restaurant.HasValue) context.Request.Headers["X-Active-Restaurant-Id"] = restaurant.Value.ToString();
        return FeedbackForHttp(db, Mock.Of<IHttpContextAccessor>(value => value.HttpContext == context), storage, translations, pushConfig);
    }

    /// <summary>Eyni real backend xidmətini birbaşa test və MVC testhost üçün qurur; xarici provayder çağırılmır.</summary>
    private static CustomerFeedbackManager FeedbackForHttp(ECafeDbContext db, IHttpContextAccessor http,
        IMinioService? storage = null, ITranslationService? translations = null,
        Microsoft.Extensions.Configuration.IConfiguration? pushConfig = null)
    {
        var users = new UserRepository(db);
        var sessions = new UserRefreshTokenRepository(db);
        var permissions = new BaseRepository<RolePermission>(db);
        var dispatcher = Mock.Of<INotificationChangeDispatcher>();
        var catalog = new Mock<ITranslationService>();
        catalog.Setup(row => row.GetPublishedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new TranslationBootstrap().Snapshot);
        IFeedbackAudienceAccessPolicy[] policies = [new CustomerFeedbackAudiencePolicy(),
            new ManagerFeedbackAudiencePolicy(new UserRestaurantRepository(db), permissions), new PlatformFeedbackAudiencePolicy(permissions)];
        var access = new CustomerFeedbackAccess(users, sessions, policies, http, TimeProvider.System);
        return new(new FeedbackRepository(db), new BaseRepository<FeedbackEntry>(db), new BaseRepository<FeedbackRead>(db),
            new BaseRepository<FeedbackOperation>(db), new BaseRepository<AuditLog>(db), new BaseRepository<Reservation>(db),
            new BaseRepository<Order>(db), new RestaurantRepository(db), new Transactions(db), access,
            new CustomerFeedbackMedia(new FileRepository(db), new FileTypeRepository(db), storage ?? AnnouncementStorage().Object),
            new CustomerFeedbackNotifications(users, permissions, new BaseRepository<Notification>(db), translations ?? catalog.Object, dispatcher, TimeProvider.System,
                new ECafe.Infrastructure.Services.AudienceNotificationWriter(db,
                    new ECafe.Infrastructure.Services.MobilePushOutboxWriter(db, pushConfig ?? new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()),
                    pushConfig ?? new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(), TimeProvider.System)),
            dispatcher, TimeProvider.System);
    }

    /// <summary>Ziyarət və ödəniş tələb etməyən minimal məxfi restoran müraciətidir.</summary>
    private static FeedbackCreateRequest FeedbackDraft() => new(Guid.NewGuid(), "restaurant", 1001, "Private text: request");
}
