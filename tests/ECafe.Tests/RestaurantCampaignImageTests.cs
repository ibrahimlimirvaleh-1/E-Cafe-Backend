using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class RestaurantCampaignImageTests
{
    [Fact]
    public async Task RetiredPaymentReceiptGuardCannotBeBypassedByMalformedCampaignBinding()
    {
        var access = new Mock<IRestaurantCampaignAccess>(MockBehavior.Strict);
        var policy = new FileAccessPolicy(new HttpContextAccessor(), Mock.Of<IAuthorizationService>(), access.Object);
        var file = new ECafe.Domain.Entities.File
        {
            FileTypeId = (int)FileTypeCode.PaymentReceipt,
            RestaurantCampaigns = [new RestaurantCampaign { RestaurantId = RestaurantId }]
        };
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => policy.EnsureCurrentUserCanAccessAsync(file));
        Assert.Equal(ErrorCode.ManualPaymentRetired, error.Code);
        Assert.Equal(ErrorCode.ManualPaymentRetired, Assert.Throws<ForbiddenException>(() => policy.EnsureCurrentUserCanAccess(file)).Code);
        access.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".jpeg")]
    [InlineData(".png")]
    [InlineData(".webp")]
    [InlineData(".avif")]
    public async Task OwnPrivateOptionalImageIsScopedAndExcludedFromCleanup(string extension)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var fileId = await f.ImageAsync(extension);
        var row = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        Assert.Equal($"/api/v1/restaurants/{RestaurantId}/campaigns/{row.Id}/image", row.ImageUrl);
        Assert.Null(await f.Files.GetAttachableByIdAsync(fileId));
        Assert.True(await f.Files.IsAttachedAsync(fileId));
        Assert.Empty(await f.Files.GetUnattachedOlderThanAsync(DateTime.UtcNow.AddDays(1), 100));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ImageAsync(RestaurantId, row.Id, true, default));
        Assert.Equal("image/jpeg", (await f.Service.ImageAsync(RestaurantId, row.Id, false, default)).ContentType);
        var published = await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(1), true, default);
        var card = Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Equal($"/api/v1/public/restaurants/{RestaurantId}/campaigns/{row.Id}/image", card.ImageUrl);
        Assert.Equal(3, (await f.Service.ImageAsync(RestaurantId, row.Id, true, default)).Bytes.Length);
        await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(2), false, default);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ImageAsync(RestaurantId, row.Id, true, default));
        Assert.Single((await f.Service.PageAsync(RestaurantId, null, default)).Items);
    }

    [Theory]
    [InlineData(".pdf", null, 8)]
    [InlineData(".svg", null, 8)]
    [InlineData(".jpg", "999", 8)]
    [InlineData(".jpg", null, 1)]
    public async Task ForeignPublicOrDocumentUploadsCannotBeCampaignImages(string extension, string? owner, int type)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var fileId = await f.ImageAsync(extension, owner, type);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId,
            RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default));
        Assert.Equal(ErrorCode.FileNotFoundOrAlreadyAttached, error.Code);
        Assert.Empty(await f.Db.RestaurantCampaigns.ToListAsync());
    }

    [Fact]
    public async Task AttachedImageCannotBeReusedAndRemovalLeavesPrivateUploadUnattached()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var fileId = await f.ImageAsync();
        var row = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId,
            RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default));
        var changed = await f.Service.UpdateAsync(RestaurantId, row.Id, new(1, "Text only", "No picture", null), default);
        Assert.Null(changed.ImageUrl);
        Assert.False(await f.Files.IsAttachedAsync(fileId));
        Assert.NotNull(await f.Files.GetAttachableByIdAsync(fileId));
    }

    [Fact]
    public async Task GenericPrivateFileRouteAlsoRequiresLiveOwnManagerNotUploaderFallback()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var fileId = await f.ImageAsync();
        await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        var file = (await f.Files.GetWithUsageByIdAsync(fileId))!;
        var policy = new FileAccessPolicy(new HttpContextAccessor { HttpContext = f.Http }, Mock.Of<IAuthorizationService>(), f.Access);
        await policy.EnsureCurrentUserCanAccessAsync(file);
        f.SetPrincipal(selectedRestaurant: RestaurantId + 1);
        await Assert.ThrowsAsync<ForbiddenException>(() => policy.EnsureCurrentUserCanAccessAsync(file));
        Assert.Throws<ForbiddenException>(() => policy.EnsureCurrentUserCanAccess(file));
    }

    [Fact]
    public async Task UnpublishDuringStorageAwaitSuppressesLatePublicImage()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var fileId = await f.ImageAsync();
        var row = await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = fileId }, default);
        await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(1), true, default);
        f.Storage.Setup(value => value.GetFileAsync(It.IsAny<string>())).Returns(async () =>
        {
            await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(2), false, default);
            return new GetFileResponse([1], "image/jpeg");
        });
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ImageAsync(RestaurantId, row.Id, true, default));
    }
}
