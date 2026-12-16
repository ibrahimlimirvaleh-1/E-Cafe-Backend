using ECafe.Application.Repository;
using ECafe.Domain.Entities;

namespace ECafe.Application.Repositories;

public interface ISiteHolidaySettingRepository : IBaseRepository<SiteHolidaySetting>
{
    Task AcquireWriteLockAsync(CancellationToken token);
}
