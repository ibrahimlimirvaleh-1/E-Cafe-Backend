using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.FileType;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.ProductAnnouncements;
using ECafe.Domain.Enums;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class AnnouncementMediaPolicyTests
{
    [Theory]
    [InlineData(false, ".JPG, .PNG, .pdf", "IMAGE/JPEG,IMAGE/PNG,application/pdf", true)]
    [InlineData(true, ".png", "image/png", false)]
    [InlineData(false, ".pdf", "application/pdf", false)]
    public async Task PolicyUsesPrivateExistingBoundsAndCanonicalImageOnlyTypes(bool isPublic, string extensions, string mimes, bool available)
    {
        var types = new Mock<IFileTypeRepository>();
        types.Setup(value => value.GetByTypeAsync(FileTypeCode.TemporaryUpload, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ECafe.Domain.Entities.FileType { Id = (int)FileTypeCode.TemporaryUpload, IsPublic = isPublic,
                AllowedExtensions = extensions, AllowedMimeTypes = mimes, MaxSizeMb = 7 });
        var policy = await new ProductAnnouncementMedia(Mock.Of<IFileRepository>(), types.Object, Mock.Of<IMinioService>()).PolicyAsync(default);
        if (!available) Assert.Null(policy);
        else
        {
            Assert.NotNull(policy);
            Assert.Equal(7 * 1024 * 1024, policy.MaximumBytes);
            Assert.Equal(new[] { ".jpg", ".png" }, policy.Extensions);
            Assert.Equal(new[] { "image/jpeg", "image/png" }, policy.ContentTypes);
        }
    }
}
