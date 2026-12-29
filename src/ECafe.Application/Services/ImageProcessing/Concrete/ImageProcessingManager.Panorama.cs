using ECafe.Application.DTOs.File;
using ECafe.Application.Services.FileValidation;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Domain.Exceptions;
using ImageMagick;
using Microsoft.AspNetCore.Http;

namespace ECafe.Application.Services.ImageProcessing.Concrete;

public sealed partial class ImageProcessingManager : IPanoramaImageService, IFloorPlanImageService
{
    public int MaxDimension => _options.MaxInputDimension;
    public long MaxPixels => _options.MaxInputPixels;

    /// <summary>Ortaq semafor altında tək-kadr 2:1 rasteri ölçünü dəyişmədən təmizləyir; adi optimizasiya off olsa da təhlükəsizlik yoxlanır.</summary>
    public Task<PanoramaImageResult> PrepareAsync(IFormFile file, FileUploadPolicy policy, CancellationToken token)
        => PrepareSingleRasterAsync(file, policy, panorama: true, token);

    /// <summary>Zal planının orientasiyasını düzəldir və metadatanı silir, oxunaqlıq üçün ölçünü azaltmır.</summary>
    public async Task<FloorPlanRaster> PrepareFloorPlanAsync(IFormFile file, CancellationToken token)
    {
        var result = await PrepareSingleRasterAsync(file, Services.FloorPlans.FloorPlanMediaPolicy.Create(), panorama: false, token);
        return new(result.Image.Bytes!, result.Image.ContentType, result.Width, result.Height);
    }

    /// <summary>Hər iki media növünün eyni resurs və dekoder sərhədindən keçməsini təmin edir.</summary>
    private async Task<PanoramaImageResult> PrepareSingleRasterAsync(IFormFile file, FileUploadPolicy policy, bool panorama, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileUploadValidation.EnsureSizeIsAllowed(file.Length, policy);
        var mime = FileUploadValidation.ValidateFileNameAndContentType(file.FileName, file.ContentType, policy);
        if (mime is not ("image/jpeg" or "image/png" or "image/webp"))
            throw new BusinessRuleException(ErrorCode.UnsupportedFileType);
        await FileUploadValidation.ValidateSignatureAsync(file, mime, token);
        if (!await _operations.WaitAsync(TimeSpan.FromSeconds(_options.QueueTimeoutSeconds), token))
            throw new BusinessRuleException(ErrorCode.ImageProcessingBusy);
        try
        {
            var settings = new MagickReadSettings { Format = InputFormat(mime), FrameIndex = 0, FrameCount = 2 };
            using (var headers = new MagickImageCollection())
            {
                await using var stream = file.OpenReadStream();
                await headers.PingAsync(stream, settings, token);
                EnsureSingleRasterSafe(headers, panorama);
            }
            await using var input = file.OpenReadStream();
            using var images = new MagickImageCollection();
            await images.ReadAsync(input, settings, token);
            EnsureSingleRasterSafe(images, panorama);
            var image = images[0];
            image.AutoOrient();
            EnsureSingleRasterSafe(images, panorama);
            image.Strip();
            image.Format = InputFormat(mime);
            await using var output = new MemoryStream();
            await image.WriteAsync(output, image.Format, token);
            token.ThrowIfCancellationRequested();
            var bytes = output.ToArray();
            FileUploadValidation.EnsureSizeIsAllowed(bytes.LongLength, policy);
            return new(ImageProcessingResult.Optimized(bytes, file.FileName, mime), checked((int)image.Width), checked((int)image.Height));
        }
        catch (MagickException) { throw new BusinessRuleException(ErrorCode.FileContentTypeMismatch); }
        finally { _operations.Release(); }
    }

    /// <summary>Tək kadr və piksel büdcəsini yoxlayır; 2:1 proyeksiyanı yalnız panorama üçün tələb edir.</summary>
    private void EnsureSingleRasterSafe(MagickImageCollection images, bool panorama)
    {
        EnsureImagesAreSafe(images);
        if (panorama && (images.Count != 1 || images[0].Width != 2L * images[0].Height))
            throw new BusinessRuleException(ErrorCode.TablePanoramaProjectionInvalid);
        if (images.Count != 1)
            throw new BusinessRuleException(ErrorCode.ImageLimitsExceeded);
    }
}
