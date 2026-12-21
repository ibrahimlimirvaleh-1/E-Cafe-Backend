using ECafe.Application.DTOs.File;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ImageMagick;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ECafe.Tests;

public sealed class TablePanoramaImageTests
{
    [Theory]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("webp")]
    public async Task PanoramaPreservesResolutionEvenWhenOrdinaryOptimizationIsDisabled(string format)
    {
        using var processor = Processor(("Enabled", "false"), ("MaxWidth", "8"), ("MaxHeight", "8"));
        var result = await processor.OptimizeForUploadAsync(Input(Bytes(160, 80, format), format), Policy(), FileTypeCode.TablePanorama);
        Assert.True(result.IsOptimized);
        Assert.Equal("image/" + format, result.ContentType);
        using var decoded = new MagickImage(result.Bytes!);
        Assert.Equal(160u, decoded.Width);
        Assert.Equal(80u, decoded.Height);
        Assert.Null(decoded.GetAttribute("comment"));
        Assert.Empty(decoded.ProfileNames);
    }

    [Theory]
    [InlineData(32, 32)]
    [InlineData(64, 16)]
    [InlineData(16, 32)]
    public async Task NonEquirectangularImagesAreRejectedInsteadOfStretched(int width, int height)
    {
        using var processor = Processor();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            processor.PrepareAsync(Input(Bytes(width, height)), Policy(), default));
        Assert.Equal(ErrorCode.TablePanoramaProjectionInvalid, error.Code);
    }

    [Fact]
    public async Task AnimationDoesNotSilentlyBecomeOneFrame()
    {
        using var frames = new MagickImageCollection();
        frames.Add(new MagickImage(MagickColors.Red, 64, 32) { AnimationDelay = 10 });
        frames.Add(new MagickImage(MagickColors.Blue, 64, 32) { AnimationDelay = 10 });
        using var processor = Processor();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            processor.PrepareAsync(Input(frames.ToByteArray(MagickFormat.WebP), "webp"), Policy(), default));
        Assert.Equal(ErrorCode.TablePanoramaProjectionInvalid, error.Code);
    }

    [Theory]
    [InlineData("MaxInputDimension", "32")]
    [InlineData("MaxInputPixels", "100")]
    public async Task PanoramaUsesExistingGlobalRasterBounds(string key, string value)
    {
        using var processor = Processor((key, value));
        Assert.Equal(ErrorCode.ImageLimitsExceeded, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            processor.PrepareAsync(Input(Bytes(64, 32)), Policy(), default))).Code);
    }

    [Fact]
    public async Task InvalidSignatureAndCancelledRequestNeverBypassDecoderSafety()
    {
        using var processor = Processor(("MaxConcurrentOperations", "1"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => processor.PrepareAsync(Input("<svg/>"u8.ToArray()), Policy(), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            processor.PrepareAsync(Input(Bytes(64, 32)), Policy(), new CancellationToken(true)));
        Assert.Equal(64, (await processor.PrepareAsync(Input(Bytes(64, 32)), Policy(), default)).Width);
    }

    [Fact]
    public async Task AvifIsNotAcceptedAsAnUnspecifiedPanoramaProjection()
    {
        using var processor = Processor();
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            processor.PrepareAsync(Input(Bytes(64, 32, "avif"), "avif"), Policy(), default));
    }

    /// <summary>Yalnız sintetik rəng rasteri qurur; real restoran şəkli və demo asset istifadə etmir.</summary>
    internal static byte[] Bytes(int width = 64, int height = 32, string format = "png")
    {
        using var image = new MagickImage(MagickColors.Red, (uint)width, (uint)height) { Comment = "private metadata" };
        return image.ToByteArray(Enum.Parse<MagickFormat>(format, true));
    }

    /// <summary>Kiçik yaddaş faylını mövcud multipart parserinə uyğunlaşdırır.</summary>
    private static FormFile Input(byte[] bytes, string format = "png")
        => new(new MemoryStream(bytes), 0, bytes.Length, "File", "panorama." + format)
            { Headers = new HeaderDictionary(), ContentType = "image/" + format };

    /// <summary>Mövcud standart 10 MiB image upload siyasətini təkrarlayır.</summary>
    private static FileUploadPolicy Policy() => new()
        { AllowedExtensions = ".jpg,.jpeg,.png,.webp", AllowedMimeTypes = "image/jpeg,image/png,image/webp", MaxSizeMb = 10 };

    /// <summary>Eyni production singleton emalçısını ayrıca texniki konfiq ilə sınağa verir.</summary>
    private static ImageProcessingManager Processor(params (string Key, string Value)[] values)
        => new(new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(value => "ImageProcessing:" + value.Key, value => (string?)value.Value)).Build());
}
