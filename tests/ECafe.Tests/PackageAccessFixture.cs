using ECafe.Application.Services.Packages;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.RestaurantContract;
using Moq;

namespace ECafe.Tests;

internal static class PackageAccessFixture
{
    /// <summary>Real test kontekstinə bağlı paket hüququ xidmətini yaradır.</summary>
    public static RestaurantPackageAccess For(ECafeDbContext db, TimeProvider? clock = null)
        => new(new RestaurantContractRepository(db), new RestaurantRepository(db), clock ?? TimeProvider.System);

    /// <summary>Mövcud Dashboard vahid testlərində paketsiz hesabat dövrünü dəyişmədən saxlayır.</summary>
    public static IPackageReportPeriodAccess UnrestrictedReports()
    {
        var mock = new Mock<IPackageReportPeriodAccess>();
        mock.Setup(value => value.ConstrainAsync(It.IsAny<DashboardScope>(), It.IsAny<DashboardPeriod>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DashboardScope _, DashboardPeriod period, int _, CancellationToken _) => period);
        return mock.Object;
    }
}
