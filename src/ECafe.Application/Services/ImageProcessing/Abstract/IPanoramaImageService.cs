using ECafe.Application.DTOs.File;
using Microsoft.AspNetCore.Http;
namespace ECafe.Application.Services.ImageProcessing.Abstract;
public interface IPanoramaImageService
{
    int MaxDimension { get; }
    long MaxPixels { get; }
    Task<PanoramaImageResult> PrepareAsync(IFormFile file, FileUploadPolicy policy, CancellationToken token);
}
