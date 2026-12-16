using ECafe.Application.DTOs.SiteAppearance;

namespace ECafe.Application.Services.SiteAppearance;

public interface ISiteHolidayService
{
    Task<SiteHolidayAdminResponse> GetAdminAsync(CancellationToken token);
    Task<SiteHolidayAdminResponse> SaveAsync(SiteHolidayWriteRequest request, CancellationToken token);
    Task<SiteHolidayPublicResponse> GetPublicAsync(CancellationToken token);
}
