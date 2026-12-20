using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnnouncementPresentationRechecksUnpublishOrAdminPermissionAfterStorageWait(bool revokePermission)
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int id;
        await using (var db = fixture.Context())
        {
            var image = await AnnouncementImageAsync(db);
            id = (await Announcements(db, RoleCode.SuperAdmin).CreateAsync(AnnouncementDraft() with { ImageFileId = image }, default)).Id;
            await Announcements(db, RoleCode.SuperAdmin).SetPublishedAsync(id, new(1), true, default);
        }
        if (!revokePermission) await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = AnnouncementStorage();
        storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).Returns(async () =>
        { entered.TrySetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(15)); return AnnouncementBytes(); });
        await using var reader = fixture.Context();
        var operation = Announcements(reader, revokePermission ? RoleCode.SuperAdmin : RoleCode.Customer, storage: storage.Object)
            .ImageAsync(id, 1, revokePermission, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using (var change = fixture.Context())
        {
            if (revokePermission)
                change.RolePermissions.Remove(await change.RolePermissions.SingleAsync(value => value.RoleId == 1 &&
                    value.PermissionId == (int)PermissionCode.ManageProductAnnouncements));
            else (await change.ProductAnnouncements.SingleAsync(value => value.Id == id)).PublishedAtUtc = null;
            await change.SaveChangesAsync();
        }
        release.TrySetResult();
        if (revokePermission) await Assert.ThrowsAsync<ForbiddenException>(() => operation);
        else await Assert.ThrowsAsync<NotFoundException>(() => operation);
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationParallelAttachmentHasOnlyOneWinnerAndNoOrphanAnnouncement()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int image;
        await using (var db = fixture.Context()) image = await AnnouncementImageAsync(db);
        await using var first = fixture.Context();
        await using var second = fixture.Context();
        var request = AnnouncementDraft() with { ImageFileId = image };
        var attempts = new[] {
            Task.Run(() => Announcements(first, RoleCode.SuperAdmin).CreateAsync(request, default)),
            Task.Run(() => Announcements(second, RoleCode.SuperAdmin).CreateAsync(request, default)) };
        try { await Task.WhenAll(attempts); } catch (BusinessRuleException) { }
        _ = Assert.Single(attempts, value => value.IsCompletedSuccessfully);
        Assert.IsType<BusinessRuleException>(Assert.Single(attempts, value => value.IsFaulted).Exception!.InnerException);
        await using var read = fixture.Context();
        Assert.Equal(1, await read.ProductAnnouncements.CountAsync(value => value.ImageFileId == image));
        Assert.Equal(2, await read.ProductAnnouncements.CountAsync());
        Assert.Equal(1, await read.Set<ECafe.Domain.Entities.AuditLog>().CountAsync(value => value.Action == ECafe.Application.Common.Audit.AuditActions.ProductAnnouncementCreated));
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationRejectsInvalidLabelsAndPreservesCanonicalVersionOnConflict()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        await using var db = fixture.Context();
        var service = Announcements(db, RoleCode.SuperAdmin);
        foreach (var label in new[] { new string('x', 121), "<script>alert(1)</script>", "Read\nMore", "Read\tMore" })
        {
            var invalid = AnnouncementDraft() with { Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = label }).ToArray() };
            await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(invalid, default));
        }
        var saved = await service.CreateAsync(AnnouncementDraft() with {
            Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = new string('x', 120) }).ToArray() }, default);
        var image = await AnnouncementImageAsync(db);
        await service.UpdateAsync(saved.Id, AnnouncementDraft() with { ExpectedVersion = 1, ImageFileId = image }, default);
        var changed = await Assert.ThrowsAsync<BusinessRuleException>(() => service.UpdateAsync(saved.Id,
            AnnouncementDraft() with { ExpectedVersion = 1, ImageFileId = null,
                Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = null }).ToArray() }, default));
        Assert.Equal(ErrorCode.AnnouncementChanged, changed.Code);
        await using var read = fixture.Context();
        var canonical = await read.ProductAnnouncements.Include(value => value.Texts).SingleAsync(value => value.Id == saved.Id);
        Assert.Equal(2, canonical.Version);
        Assert.Equal(image, canonical.ImageFileId);
        Assert.All(canonical.Texts, text => Assert.Equal(120, text.ButtonLabel!.Length));
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationImageUsesSameStaffScopeAndRejectsCorruptStorageBytes()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int id;
        await using (var db = fixture.Context())
        {
            db.Restaurants.Add(new ECafe.Domain.Entities.Restaurant { Id = 2002, Name = "Foreign", Location = "Baku", Phone = "2002", IsActive = true });
            await db.SaveChangesAsync();
            var image = await AnnouncementImageAsync(db);
            id = (await Announcements(db, RoleCode.SuperAdmin).CreateAsync(AnnouncementDraft() with { ImageFileId = image,
                Destination = ProductAnnouncementPolicy.InternalLink, TargetPath = "/restaurants/2002#restaurant-reviews", RestaurantId = 2002,
                RoleIds = [1, 3, 5] }, default)).Id;
            await Announcements(db, RoleCode.SuperAdmin).SetPublishedAsync(id, new(1), true, default);
        }
        await AnnouncementRoleAsync(fixture, RoleCode.Manager);
        await using (var foreign = fixture.Context())
            await Assert.ThrowsAsync<NotFoundException>(() => Announcements(foreign, RoleCode.Manager, RoleCode.Manager, 1001,
                storage: AnnouncementStorage().Object).ImageAsync(id, 1, false, default));
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        await using var customer = fixture.Context();
        Assert.NotEmpty((await Announcements(customer, storage: AnnouncementStorage().Object).ImageAsync(id, 1, false, default)).Bytes);
        var corrupt = AnnouncementStorage();
        corrupt.Setup(value => value.GetFileAsync(It.IsAny<string>())).ReturnsAsync(new ECafe.Application.DTOs.File.GetFileResponse([1, 2, 3], "image/png", "unsafe.png"));
        await Assert.ThrowsAsync<NotFoundException>(() => Announcements(customer, storage: corrupt.Object).ImageAsync(id, 1, false, default));
    }
}
