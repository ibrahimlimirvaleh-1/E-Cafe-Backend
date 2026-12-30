using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Policies;

namespace ECafe.Application.Services.Packages;

public interface IPackageReportPeriodAccess
{
    Task<DashboardPeriod> ConstrainAsync(DashboardScope scope, DashboardPeriod requested, int dayStartHour, CancellationToken token);
}
