using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.Features.Queries.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;
using StoredFile = ECafe.Domain.Entities.File;

namespace ECafe.Tests;

public sealed class FileLiveMembershipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevokedRestaurantMembershipCannotReadFileBeforeStorage(bool itemImage)
    {
        var membership = new Mock<IUserRestaurantAccessCache>();
        membership.Setup(x => x.GetActiveRoleIdAsync(5, 1)).ReturnsAsync((int?)null);
        var file = RestaurantFile(itemImage);
        var repository = new Mock<IFileRepository>();
        repository.Setup(x => x.GetWithUsageByIdAsync(10)).ReturnsAsync(file);
        var storage = new Mock<IMinioService>();
        var handler = new DownloadFileQueryHandler(repository.Object, storage.Object, Policy(membership.Object), Mock.Of<IContractDocumentGenerator>());
        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new DownloadFileQuery { FileId = 10 }, default));
        membership.Verify(x => x.GetActiveRoleIdAsync(5, 1), Times.Once);
        storage.Verify(x => x.GetFileAsync(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData(RoleCode.Owner)]
    [InlineData(RoleCode.Manager)]
    [InlineData(RoleCode.Waiter)]
    [InlineData(RoleCode.Kitchen)]
    public async Task CurrentMembershipWorksWithoutStaleRestaurantClaims(RoleCode role)
    {
        var membership = new Mock<IUserRestaurantAccessCache>();
        membership.Setup(x => x.GetActiveRoleIdAsync(5, 1)).ReturnsAsync((int)role);
        await Policy(membership.Object, claimedRestaurant: "99").EnsureCurrentUserCanAccessAsync(RestaurantFile(false));
        membership.Verify(x => x.GetActiveRoleIdAsync(5, 1), Times.Once);
    }

    [Fact]
    public async Task AnotherRestaurantsMembershipCannotAuthorizeTheTargetFile()
    {
        var membership = new Mock<IUserRestaurantAccessCache>();
        membership.Setup(x => x.GetActiveRoleIdAsync(5, 1)).ReturnsAsync((int)RoleCode.Owner);
        var file = RestaurantFile(false);
        file.Restaurant!.Id = 2;
        await Assert.ThrowsAsync<ForbiddenException>(() => Policy(membership.Object).EnsureCurrentUserCanAccessAsync(file));
    }

    [Fact]
    public async Task EveryLinkedItemRestaurantMustBeCurrentlyAccessible()
    {
        var membership = new Mock<IUserRestaurantAccessCache>();
        membership.Setup(x => x.GetActiveRoleIdAsync(5, 1)).ReturnsAsync((int)RoleCode.Owner);
        var file = RestaurantFile(true);
        file.Items.Add(new Item { RestaurantId = 2 });
        await Assert.ThrowsAsync<ForbiddenException>(() => Policy(membership.Object).EnsureCurrentUserCanAccessAsync(file));
    }

    [Fact]
    public async Task DatabaseFailureDoesNotFallBackToOldClaims()
    {
        var membership = new Mock<IUserRestaurantAccessCache>();
        membership.Setup(x => x.GetActiveRoleIdAsync(5, 1)).ThrowsAsync(new InvalidOperationException("Synthetic DB unavailable"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Policy(membership.Object).EnsureCurrentUserCanAccessAsync(RestaurantFile(false)));
    }

    [Fact]
    public async Task MissingMembershipServiceFailsClosedForRestaurantFiles()
        => await Assert.ThrowsAsync<ForbiddenException>(() => Policy(null).EnsureCurrentUserCanAccessAsync(RestaurantFile(false)));

    [Fact]
    public async Task PlatformAdminDoesNotNeedAStaffAssignment()
    {
        var membership = new Mock<IUserRestaurantAccessCache>(MockBehavior.Strict);
        await Policy(membership.Object, RoleCode.SuperAdmin).EnsureCurrentUserCanAccessAsync(RestaurantFile(false));
        membership.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SynchronousEntryCannotSkipLiveRestaurantCheck(bool itemImage)
        => Assert.Throws<ForbiddenException>(() => Policy(Mock.Of<IUserRestaurantAccessCache>()).EnsureCurrentUserCanAccess(RestaurantFile(itemImage)));

    [Fact]
    public async Task OwnTemporaryUploadStillWorksWithoutRestaurantMembership()
        => await Policy(null).EnsureCurrentUserCanAccessAsync(new StoredFile
            { FileTypeId = (int)FileTypeCode.TemporaryUpload, CreatedBy = "5" });

    [Theory]
    [InlineData("5", true)]
    [InlineData("99", false)]
    public async Task TemporaryUploadOwnershipStillTakesPriorityOverRestaurantLinks(string uploader, bool allowed)
    {
        var membership = new Mock<IUserRestaurantAccessCache>(MockBehavior.Strict);
        var file = RestaurantFile(false);
        file.FileTypeId = (int)FileTypeCode.TemporaryUpload;
        file.CreatedBy = uploader;
        if (allowed) await Policy(membership.Object).EnsureCurrentUserCanAccessAsync(file);
        else await Assert.ThrowsAsync<ForbiddenException>(() => Policy(membership.Object).EnsureCurrentUserCanAccessAsync(file));
        membership.VerifyNoOtherCalls();
    }

    /// <summary>Köhnə token restoranını saxtalaşdırılmış etibarlı test principal-ında saxlayır; canlı aidiyyət ayrıca mock ilə verilir.</summary>
    private static FileAccessPolicy Policy(IUserRestaurantAccessCache? membership, RoleCode role = RoleCode.Owner, string claimedRestaurant = "1")
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("userId", "5"),
                new Claim(ClaimTypes.Role, ((int)role).ToString()), new Claim("restaurantId", claimedRestaurant) }, "test"))
        };
        return new FileAccessPolicy(new HttpContextAccessor { HttpContext = http }, Mock.Of<IAuthorizationService>(),
            restaurantAccess: membership);
    }

    /// <summary>Yalnız sintetik restoran/menyu şəkli yaradır; ödəniş və kassa məlumatı istifadə etmir.</summary>
    private static StoredFile RestaurantFile(bool itemImage)
    {
        var file = new StoredFile { Id = 10, Token = "synthetic-image", Name = "image", Extension = ".png",
            FileTypeId = (int)(itemImage ? FileTypeCode.MenuItemImage : FileTypeCode.RestaurantImage) };
        if (itemImage) file.Items.Add(new Item { RestaurantId = 1 });
        else file.Restaurant = new Restaurant { Id = 1 };
        return file;
    }
}
