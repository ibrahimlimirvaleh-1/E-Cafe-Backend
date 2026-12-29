using ECafe.Application.DTOs.File;

namespace ECafe.Application.Services.FloorPlans;

public static class FloorPlanMediaPolicy
{
    public const int MaxSizeMb = 10;
    public const long MaxRequestBytes = MaxSizeMb * 1024L * 1024L + 64 * 1024;

    /// <summary>Məxfi zal planı üçün mövcud tək-kadr raster formatlarının sərhədini verir.</summary>
    public static FileUploadPolicy Create() => new()
    {
        AllowedExtensions = ".jpg,.jpeg,.png,.webp",
        AllowedMimeTypes = "image/jpeg,image/png,image/webp",
        MaxSizeMb = MaxSizeMb
    };
}
