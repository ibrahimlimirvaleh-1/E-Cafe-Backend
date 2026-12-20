using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories.File;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Npgsql;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task AnnouncementPresentationPreservesOmittedFieldsLocalizesLabelsAndClearsOnlyExplicitValues()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int fileId;
        int id;
        await using (var db = fixture.Context())
        {
            fileId = await AnnouncementImageAsync(db);
            var service = Announcements(db, RoleCode.SuperAdmin);
            var request = AnnouncementDraft() with { ImageFileId = fileId,
                Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = text.Language == "az" ? "Rəylərə bax" : null }).ToArray() };
            var saved = await service.CreateAsync(request, default);
            id = saved.Id;
            Assert.Equal(fileId, saved.ImageFileId);
            Assert.Equal($"/api/v1/admin/announcements/{id}/image?version=1", saved.ImageUrl);
            var legacyEdit = AnnouncementDraft() with { ExpectedVersion = 1 };
            Assert.False(legacyEdit.HasImageFileId);
            saved = await service.UpdateAsync(id, legacyEdit, default);
            Assert.Equal(fileId, saved.ImageFileId);
            Assert.Equal("Rəylərə bax", saved.Texts.Single(text => text.Language == "az").ButtonLabel);
            await service.SetPublishedAsync(id, new(2), true, default);
        }
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            await using var customer = fixture.Context();
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("az");
            var card = Assert.Single((await Announcements(customer).PendingAsync(default)).Items);
            Assert.Equal("Rəylərə bax", card.ButtonLabel);
            Assert.Equal($"/api/v1/announcements/{id}/image?version=2", card.ImageUrl);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Assert.Null(Assert.Single((await Announcements(customer).PendingAsync(default)).Items).ButtonLabel);
        }
        finally { CultureInfo.CurrentUICulture = culture; }
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        await using var admin = fixture.Context();
        var manager = Announcements(admin, RoleCode.SuperAdmin);
        await manager.SetPublishedAsync(id, new(2), false, default);
        var cleared = await manager.UpdateAsync(id, AnnouncementDraft() with { ExpectedVersion = 2, ImageFileId = null,
            Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = " " }).ToArray() }, default);
        Assert.Null(cleared.ImageFileId);
        Assert.Null(cleared.ImageUrl);
        Assert.All(cleared.Texts, text => Assert.Null(text.ButtonLabel));
        Assert.NotNull(await new FileRepository(admin).GetAttachableByIdAsync(fileId));
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationRejectsForeignPublicDocumentReusedImagesAndProtectsCleanupAndGenericReads()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        await using var db = fixture.Context();
        var service = Announcements(db, RoleCode.SuperAdmin);
        var foreign = await AnnouncementImageAsync(db, creator: "other-admin");
        var document = await AnnouncementImageAsync(db, extension: ".pdf");
        var publicImage = await AnnouncementImageAsync(db, type: FileTypeCode.MenuItemImage);
        foreach (var id in new[] { foreign, document, publicImage })
            await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(AnnouncementDraft() with { ImageFileId = id }, default));
        var imageId = await AnnouncementImageAsync(db);
        await service.CreateAsync(AnnouncementDraft() with { ImageFileId = imageId }, default);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(AnnouncementDraft() with { ImageFileId = imageId }, default));
        var files = new FileRepository(db);
        Assert.True(await files.IsAttachedAsync(imageId));
        Assert.Null(await files.GetAttachableByIdAsync(imageId));
        Assert.DoesNotContain(await files.GetUnattachedOlderThanAsync(DateTime.UtcNow.AddDays(1), 100), file => file.Id == imageId);
        var attached = (await files.GetWithUsageByIdAsync(imageId))!;
        Assert.Single(attached.ProductAnnouncements);
        var access = new ECafe.Application.Services.FileAccess.Concrete.FileAccessPolicy(new Microsoft.AspNetCore.Http.HttpContextAccessor(), Mock.Of<Microsoft.AspNetCore.Authorization.IAuthorizationService>());
        Assert.Throws<ForbiddenException>(() => access.EnsureCurrentUserCanAccess(attached));
        await Assert.ThrowsAsync<ForbiddenException>(() => access.EnsureCurrentUserCanAccessAsync(attached));
        Assert.Null(await files.GetPublicByTokenAsync(attached.Token));
        attached.FileTypeId = (int)FileTypeCode.MenuItemImage;
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.SaveChangesAsync());
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationHttpUsesPrivateBinaryRoutesAndNeverReturnsImagesForDraftsOldVersionsOrUnpublishedItems()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int imageId;
        await using (var db = fixture.Context()) imageId = await AnnouncementImageAsync(db);
        await using var app = await AnnouncementHostAsync(fixture, () => true, AnnouncementStorage().Object);
        using var client = app.GetTestClient();
        const string root = "/api/v1/admin/announcements";
        client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "1");
        var caps = (await client.GetFromJsonAsync<AnnouncementCapabilities>(root + "/capabilities"))!;
        Assert.Equal(120, caps.MaximumButtonLabelLength);
        Assert.Equal((int)FileTypeCode.TemporaryUpload, caps.Image!.FileTypeId);
        Assert.Equal(10 * 1024 * 1024, caps.Image.MaximumBytes);
        Assert.DoesNotContain(".pdf", caps.Image.Extensions);
        using var created = await client.PostAsJsonAsync(root, AnnouncementDraft() with { ImageFileId = imageId });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var saved = (await created.Content.ReadFromJsonAsync<AdminAnnouncement>())!;
        using (var image = await client.GetAsync(saved.ImageUrl))
        {
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
            Assert.True(image.Headers.CacheControl!.NoStore);
            Assert.True(image.Headers.CacheControl.Private);
            Assert.Equal("nosniff", Assert.Single(image.Headers.GetValues("X-Content-Type-Options")));
        }
        var recipient = $"/api/v1/announcements/{saved.Id}/image?version=1";
        client.DefaultRequestHeaders.Clear();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(recipient)).StatusCode);
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "5");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(recipient)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(saved.ImageUrl)).StatusCode);
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        client.DefaultRequestHeaders.Clear(); client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "1");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(root + $"/{saved.Id}/publish", new AnnouncementVersionRequest(1))).StatusCode);
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        client.DefaultRequestHeaders.Clear(); client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "5");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(recipient)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(recipient.Replace("version=1", "version=2"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/api/v1/announcements/{saved.Id}/acknowledge", new AnnouncementAcknowledgeRequest(1))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(recipient)).StatusCode);
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        client.DefaultRequestHeaders.Clear(); client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "1");
        await client.PostAsJsonAsync(root + $"/{saved.Id}/unpublish", new AnnouncementVersionRequest(1));
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        client.DefaultRequestHeaders.Clear(); client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "5");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(recipient)).StatusCode);
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationMvcBindingPreservesImageAndLabelForLegacyOmittedJsonFields()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int imageId;
        await using (var db = fixture.Context()) imageId = await AnnouncementImageAsync(db);
        await using var app = await AnnouncementHostAsync(fixture, () => true, AnnouncementStorage().Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-Announcement-Role", "1");
        const string root = "/api/v1/admin/announcements";
        var draft = AnnouncementDraft() with { ImageFileId = imageId,
            Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = "Read" }).ToArray() };
        using var created = await client.PostAsJsonAsync(root, draft);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var saved = (await created.Content.ReadFromJsonAsync<AdminAnnouncement>())!;
        var legacy = JsonSerializer.SerializeToNode(AnnouncementDraft() with { ExpectedVersion = 1 }, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        legacy.Remove("imageFileId");
        foreach (var text in legacy["texts"]!.AsArray()) text!.AsObject().Remove("buttonLabel");
        using var updated = await client.PutAsJsonAsync(root + "/" + saved.Id, legacy);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var canonical = (await updated.Content.ReadFromJsonAsync<AdminAnnouncement>())!;
        Assert.Equal(2, canonical.Version);
        Assert.Equal(imageId, canonical.ImageFileId);
        Assert.All(canonical.Texts, text => Assert.Equal("Read", text.ButtonLabel));
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationDoesNotReturnBytesAfterSessionRevocationDuringStorageWait()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int id;
        await using (var db = fixture.Context())
        {
            var file = await AnnouncementImageAsync(db);
            var saved = await Announcements(db, RoleCode.SuperAdmin).CreateAsync(AnnouncementDraft() with { ImageFileId = file }, default);
            id = saved.Id;
            await Announcements(db, RoleCode.SuperAdmin).SetPublishedAsync(id, new(1), true, default);
        }
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = AnnouncementStorage();
        storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).Returns(async () =>
        { entered.TrySetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(15)); return AnnouncementBytes(); });
        await using var reader = fixture.Context();
        var operation = Announcements(reader, storage: storage.Object).ImageAsync(id, 1, false, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await using (var revoke = fixture.Context())
        {
            (await revoke.Users.SingleAsync(value => value.Id == 1001)).SessionVersion++;
            await revoke.SaveChangesAsync();
        }
        release.TrySetResult();
        await Assert.ThrowsAsync<UnauthorizedException>(() => operation);
    }

    [StockPostgresFact]
    public async Task AnnouncementPresentationMigrationPreservesLegacyAndRefusesLossyDown()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        var sql = db.GetService<IMigrationsSqlGenerator>();
        var migration = new PlatformAnnouncementPresentation();
        foreach (var command in sql.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in sql.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Null((await db.ProductAnnouncements.SingleAsync()).ImageFileId);
        Assert.All(await db.Set<ECafe.Domain.Entities.ProductAnnouncementText>().ToListAsync(), row => Assert.Null(row.ButtonLabel));
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        var saved = await Announcements(db, RoleCode.SuperAdmin).CreateAsync(AnnouncementDraft() with {
            Texts = AnnouncementDraft().Texts.Select(text => text with { ButtonLabel = "Open" }).ToArray() }, default);
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql.Generate(migration.DownOperations, db.Model).First().CommandText));
        Assert.Equal(3, await db.Set<ECafe.Domain.Entities.ProductAnnouncementText>().CountAsync(row => row.AnnouncementId == saved.Id && row.ButtonLabel == "Open"));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    /// <summary>Yalnız GUID test bazasında, upload validasiyasından keçmiş özəl şəkli təmsil edən fayl yaradır.</summary>
    private static async Task<int> AnnouncementImageAsync(ECafe.Infrastructure.Context.ECafeDbContext db, string creator = "1001",
        string extension = ".png", FileTypeCode type = FileTypeCode.TemporaryUpload)
    {
        var file = new ECafe.Domain.Entities.File { Token = "synthetic-announcement-" + Guid.NewGuid().ToString("N"), Name = "image",
            Extension = extension, FileTypeId = (int)type, Size = AnnouncementBytes().Bytes.Length, CreatedBy = creator, CreatedAt = DateTime.UtcNow, Url = "" };
        db.Files.Add(file); await db.SaveChangesAsync(); return file.Id;
    }

    /// <summary>Canlı storage-a qoşulmadan, cavabın özəl URL və upload adını xaricə çıxarmadığını sınayır.</summary>
    private static Mock<IMinioService> AnnouncementStorage()
    {
        var storage = new Mock<IMinioService>();
        storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).ReturnsAsync(AnnouncementBytes());
        return storage;
    }

    /// <summary>Binary endpoint-in format yoxlaması üçün sintetik PNG başlığını qaytarır; real şəkil və şəxsi data deyil.</summary>
    private static GetFileResponse AnnouncementBytes() => new([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], "image/png", "private-name.png", "private-url");
}
