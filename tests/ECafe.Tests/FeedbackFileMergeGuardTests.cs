using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;
using StoredFile = ECafe.Domain.Entities.File;

namespace ECafe.Tests;

public sealed class FeedbackFileMergeGuardTests
{
    [Theory]
    [InlineData(RoleCode.Customer, FileTypeCode.TemporaryUpload)]
    [InlineData(RoleCode.SuperAdmin, FileTypeCode.TemporaryUpload)]
    [InlineData(RoleCode.Manager, FileTypeCode.MenuItemImage)]
    [InlineData(RoleCode.SuperAdmin, FileTypeCode.MenuItemImage)]
    public async Task FeedbackImageDenialTakesPriorityOverUploaderAdminAndLiveRestaurantAccess(RoleCode role, FileTypeCode type)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim("userId", "42"), new Claim(ClaimTypes.Role, ((int)role).ToString(System.Globalization.CultureInfo.InvariantCulture)) }, "merge-test")) };
        var membership = new Mock<IUserRestaurantAccessCache>();
        membership.Setup(value => value.GetActiveRoleIdAsync(42, 1001)).ReturnsAsync((int)RoleCode.Manager);
        var policy = new FileAccessPolicy(Mock.Of<IHttpContextAccessor>(value => value.HttpContext == http),
            Mock.Of<IAuthorizationService>(), restaurantAccess: membership.Object);
        var file = new StoredFile { Id = 10, FileTypeId = (int)type, CreatedBy = "42", Restaurant = new Restaurant { Id = 1001 } };
        file.FeedbackEntries.Add(new FeedbackEntry { Id = 1, ThreadId = 1, ImageFileId = 10 });

        Assert.Equal(ErrorCode.AccessDenied, Assert.Throws<ForbiddenException>(() => policy.EnsureCurrentUserCanAccess(file)).Code);
        Assert.Equal(ErrorCode.AccessDenied, (await Assert.ThrowsAsync<ForbiddenException>(() => policy.EnsureCurrentUserCanAccessAsync(file))).Code);
        membership.VerifyNoOtherCalls();

        // Bağlanmamış nəzarət nümunəsi eyni uploader/admin/canlı aidiyyət qaydası ilə əvvəlki kimi açılır.
        file.FeedbackEntries.Clear();
        await policy.EnsureCurrentUserCanAccessAsync(file);
        membership.Verify(value => value.GetActiveRoleIdAsync(42, 1001),
            type == FileTypeCode.MenuItemImage && role != RoleCode.SuperAdmin ? Times.Once() : Times.Never());
    }
}
