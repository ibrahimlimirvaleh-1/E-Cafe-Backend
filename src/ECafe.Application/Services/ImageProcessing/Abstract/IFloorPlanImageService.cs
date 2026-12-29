using Microsoft.AspNetCore.Http;

namespace ECafe.Application.Services.ImageProcessing.Abstract;

public interface IFloorPlanImageService
{
    Task<FloorPlanRaster> PrepareFloorPlanAsync(IFormFile file, CancellationToken token);
}
