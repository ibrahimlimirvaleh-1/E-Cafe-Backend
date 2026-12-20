using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Repositories.File;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task FeedbackSoftDeletedRestaurantRetainsOwnedHistoryWithNullableNameAndReceipt()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var request = FeedbackDraft();
        FeedbackOperationReceipt restaurant;
        FeedbackOperationReceipt support;
        await using (var db = fixture.Context())
        {
            restaurant = await Feedback(db).CreateAsync(request, default);
            support = await Feedback(db).CreateAsync(FeedbackDraft() with { Destination = "support", RestaurantId = null }, default);
            (await db.Restaurants.SingleAsync(row => row.Id == 1001)).IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using var read = fixture.Context();
        var customer = Feedback(read);
        var page = await customer.ListAsync(new("customer"), null, false, null, default);
        Assert.Equal(2, page.Items.Count);
        Assert.False(page.HasMore);
        var historical = Assert.Single(page.Items, row => row.Id == restaurant.ThreadId);
        Assert.Equal("restaurant", historical.Destination);
        Assert.Equal(1001, historical.RestaurantId);
        Assert.Null(historical.RestaurantName);
        Assert.Equal("support", Assert.Single(page.Items, row => row.Id == support.ThreadId).Destination);
        var detail = await customer.GetAsync(new("customer"), restaurant.ThreadId, default);
        Assert.Equal(1001, detail.RestaurantId);
        Assert.Null(detail.RestaurantName);
        Assert.Equal(request.Body, Assert.Single((await customer.EntriesAsync(new("customer"), restaurant.ThreadId, 0, default)).Items).Body);
        Assert.Equal(restaurant, await customer.ByRequestAsync(new("customer"), request.RequestId, default));
        Assert.DoesNotContain((await customer.RestaurantsAsync(null, null, default)).Items, row => row.Id == 1001);
        Assert.Equal(ErrorCode.FeedbackInvalid, (await Assert.ThrowsAsync<BadRequestException>(() => customer.CreateAsync(FeedbackDraft(), default))).Code);
        await Assert.ThrowsAsync<NotFoundException>(() => Feedback(read, 1002).GetAsync(new("customer"), restaurant.ThreadId, default));
        var oversight = Feedback(read, 1005, 1);
        var observed = Assert.Single((await oversight.ListAsync(new("oversight"), null, false, null, default)).Items);
        Assert.Equal(restaurant.ThreadId, observed.Id);
        Assert.Null(observed.RestaurantName);
        Assert.False((await oversight.GetAsync(new("oversight"), restaurant.ThreadId, default)).Capabilities.CanReply);
        Assert.Equal(2, await read.FeedbackOperations.CountAsync());
        Assert.True(await read.Restaurants.IgnoreQueryFilters().AnyAsync(row => row.Id == 1001 && row.IsDeleted));
    }

    [StockPostgresFact]
    public async Task FeedbackPrivateImagesRejectReuseAndGenericPublicReadsButAllowOnlyAuthorizedThreadReaders()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int id;
        int image;
        int entry;
        await using (var db = fixture.Context())
        {
            image = await AnnouncementImageAsync(db);
            var saved = await Feedback(db).CreateAsync(FeedbackDraft() with { ImageFileId = image }, default);
            (id, entry) = (saved.ThreadId, saved.EntryId);
            await Assert.ThrowsAsync<BusinessRuleException>(() => Feedback(db).MessageAsync(new("customer"), id, new(Guid.NewGuid(), 1, "Reused", image), default));
        }
        await using (var db = fixture.Context())
        {
            var files = new FileRepository(db);
            Assert.True(await files.IsAttachedAsync(image));
            Assert.Null(await files.GetAttachableByIdAsync(image));
            Assert.DoesNotContain(await files.GetUnattachedOlderThanAsync(DateTime.UtcNow.AddDays(1), 100), row => row.Id == image);
            var file = (await files.GetWithUsageByIdAsync(image))!;
            Assert.Single(file.FeedbackEntries);
            Assert.Null(await files.GetPublicByTokenAsync(file.Token));
            var access = new ECafe.Application.Services.FileAccess.Concrete.FileAccessPolicy(new Microsoft.AspNetCore.Http.HttpContextAccessor(),
                Mock.Of<Microsoft.AspNetCore.Authorization.IAuthorizationService>());
            Assert.Throws<ForbiddenException>(() => access.EnsureCurrentUserCanAccess(file));
            await Assert.ThrowsAsync<ForbiddenException>(() => access.EnsureCurrentUserCanAccessAsync(file));
            var customerImage = await Feedback(db).ImageAsync(new("customer"), id, entry, default);
            Assert.Equal("image/png", customerImage.ContentType);
            await Feedback(db, 1003, 3, 1001).ImageAsync(new("manager", 1001), id, entry, default);
            await Feedback(db, 1005, 1).ImageAsync(new("oversight"), id, entry, default);
            await Assert.ThrowsAsync<NotFoundException>(() => Feedback(db, 1005, 1).ImageAsync(new("support"), id, entry, default));
            await Assert.ThrowsAsync<NotFoundException>(() => Feedback(db, 1002).ImageAsync(new("customer"), id, entry, default));
            var dto = Assert.Single((await Feedback(db).EntriesAsync(new("customer"), id, 0, default)).Items);
            Assert.Equal($"/api/v1/feedback/{id}/entries/{entry}/image", dto.ImageUrl);
            file.FileTypeId = (int)FileTypeCode.MenuItemImage;
            await Assert.ThrowsAsync<BusinessRuleException>(() => db.SaveChangesAsync());
        }
    }

    [StockPostgresTheory]
    [InlineData("1002", FileTypeCode.TemporaryUpload, ".png")]
    [InlineData("1001", FileTypeCode.MenuItemImage, ".png")]
    [InlineData("1001", FileTypeCode.TemporaryUpload, ".pdf")]
    public async Task FeedbackImagesRejectForeignPublicOrDocumentUploads(string creator, FileTypeCode type, string extension)
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var file = await AnnouncementImageAsync(db, creator, extension, type);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Feedback(db).CreateAsync(FeedbackDraft() with { ImageFileId = file }, default));
        await using var read = fixture.Context();
        Assert.Empty(await read.FeedbackThreads.ToListAsync());
    }

    [StockPostgresFact]
    public async Task FeedbackImageRevalidatesLiveSessionAfterStorageAndNeverReturnsLateBytes()
    {
        await using var fixture = await FeedbackFixtureAsync();
        FeedbackOperationReceipt saved;
        await using (var db = fixture.Context()) saved = await Feedback(db).CreateAsync(FeedbackDraft() with { ImageFileId = await AnnouncementImageAsync(db) }, default);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = AnnouncementStorage();
        storage.Setup(row => row.GetFileAsync(It.IsAny<string>())).Returns(async () =>
        {
            entered.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return AnnouncementBytes();
        });
        await using var read = fixture.Context();
        var downloading = Feedback(read, storage: storage.Object).ImageAsync(new("customer"), saved.ThreadId, saved.EntryId, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using (var revoke = fixture.Context())
        {
            (await revoke.Users.SingleAsync(row => row.Id == 1001)).SessionVersion++;
            await revoke.SaveChangesAsync();
        }
        release.SetResult();
        await Assert.ThrowsAsync<UnauthorizedException>(() => downloading);
    }

    [StockPostgresFact]
    public async Task FeedbackOwnRecordPickersAndLinksEnforceCustomerAndRestaurantWithoutChangingOrdersOrReservations()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        db.Tables.AddRange(new Table { Id = 4001, RestaurantId = 1001, TableNo = 1, Capacity = 2, IsActive = true },
            new Table { Id = 4002, RestaurantId = 2002, TableNo = 1, Capacity = 2, IsActive = true });
        db.Reservations.AddRange(new Reservation { Id = 5001, RestaurantId = 1001, TableId = 4001, CustomerUserId = 1001,
                ReservedAt = DateTime.UtcNow, NoShowDeadlineAt = DateTime.UtcNow.AddHours(1), StatusId = StatusIds.Reservation(ReservationStatus.Confirmed) },
            new Reservation { Id = 5002, RestaurantId = 1001, TableId = 4001, CustomerUserId = 1002,
                ReservedAt = DateTime.UtcNow, NoShowDeadlineAt = DateTime.UtcNow.AddHours(1), StatusId = StatusIds.Reservation(ReservationStatus.Confirmed) });
        db.Orders.AddRange(new Order { Id = 6001, RestaurantId = 1001, TableId = 4001, CustomerUserId = 1001, OpenedAt = DateTime.UtcNow,
                StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Created), SourceId = (int)OrderSource.Customer },
            new Order { Id = 6002, RestaurantId = 2002, TableId = 4002, CustomerUserId = 1001, OpenedAt = DateTime.UtcNow,
                StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Created), SourceId = (int)OrderSource.Customer },
            new Order { Id = 6003, RestaurantId = 1001, TableId = 4001, CustomerUserId = 1002, OpenedAt = DateTime.UtcNow,
                StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Created), SourceId = (int)OrderSource.Customer });
        await db.SaveChangesAsync();
        var customer = Feedback(db);
        Assert.Equal(5001, Assert.Single((await customer.RecordsAsync("reservation", 1001, null, default)).Items).Id);
        Assert.Equal(6001, Assert.Single((await customer.RecordsAsync("order", 1001, null, default)).Items).Id);
        Assert.Equal(new[] { 6002, 6001 }, (await customer.RecordsAsync("order", null, null, default)).Items.Select(row => row.Id));
        var linked = await customer.CreateAsync(FeedbackDraft() with { RecordKind = "reservation", RecordId = 5001 }, default);
        Assert.Equal(5001, (await customer.GetAsync(new("customer"), linked.ThreadId, default)).RecordId);
        foreach (var draft in new[] { FeedbackDraft() with { RecordKind = "reservation", RecordId = 5002 },
            FeedbackDraft() with { RecordKind = "order", RecordId = 6002 }, FeedbackDraft() with { RecordKind = "order", RecordId = 6003 } })
            await Assert.ThrowsAsync<NotFoundException>(() => customer.CreateAsync(draft, default));
        await customer.CreateAsync(FeedbackDraft() with { Destination = "support", RestaurantId = null, RecordKind = "order", RecordId = 6002 }, default);
        await using var read = fixture.Context();
        Assert.Equal(3, await read.Orders.CountAsync());
        Assert.All(await read.Reservations.ToListAsync(), row => Assert.Equal(StatusIds.Reservation(ReservationStatus.Confirmed), row.StatusId));
    }

    [StockPostgresFact]
    public async Task FeedbackPaginationFiltersUnreadBeforePageAndKeepsLongTextWithNoInventedCharacterLimit()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var customer = Feedback(db);
        var ids = new List<int>();
        for (var index = 0; index < 23; index++) ids.Add((await customer.CreateAsync(FeedbackDraft() with { Body = index == 0 ? new string('x', 5000) : "Thread " + index }, default)).ThreadId);
        var manager = Feedback(db, 1003, 3, 1001);
        var first = await manager.ListAsync(new("manager", 1001), null, true, null, default);
        Assert.Equal(20, first.Items.Count);
        Assert.True(first.HasMore);
        var second = await manager.ListAsync(new("manager", 1001), null, true, first.NextCursor, default);
        Assert.Equal(3, second.Items.Count);
        Assert.False(second.HasMore);
        Assert.Equal(23, first.Items.Concat(second.Items).Select(row => row.Id).Distinct().Count());
        foreach (var id in ids.Skip(1)) await manager.MarkReadAsync(new("manager", 1001), id, new(1), default);
        Assert.Equal(ids[0], Assert.Single((await manager.ListAsync(new("manager", 1001), "new", true, null, default)).Items).Id);
        var body = Assert.Single((await customer.EntriesAsync(new("customer"), ids[0], 0, default)).Items).Body;
        Assert.Equal(5000, body.Length);
        await Assert.ThrowsAsync<BadRequestException>(() => manager.ListAsync(new("manager", 1001), null, false, "malformed", default));
        await Assert.ThrowsAsync<BadRequestException>(() => manager.ListAsync(new("manager", 1001), "hidden", false, null, default));
    }

    [StockPostgresFact]
    public async Task FeedbackLiveAssignmentPermissionAndSessionRevocationRemainAuthoritativeForReadback()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var created = await Feedback(db).CreateAsync(FeedbackDraft(), default);
        var reply = await Feedback(db, 1003, 3, 1001).MessageAsync(new("manager", 1001), created.ThreadId, new(Guid.NewGuid(), 1, "Reply"), default);
        (await db.UserRestaurants.SingleAsync(row => row.UserId == 1003)).IsActive = false;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => Feedback(db, 1003, 3, 1001).ByRequestAsync(new("manager", 1001), reply.RequestId, default));
        db.RolePermissions.Remove(await db.RolePermissions.SingleAsync(row => row.RoleId == 3 && row.PermissionId == 34));
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => Feedback(db, 1004, 3, 1001).GetAsync(new("manager", 1001), created.ThreadId, default));
        (await db.Users.SingleAsync(row => row.Id == 1001)).SessionVersion++;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedException>(() => Feedback(db).ByRequestAsync(new("customer"), created.RequestId, default));
    }
}
