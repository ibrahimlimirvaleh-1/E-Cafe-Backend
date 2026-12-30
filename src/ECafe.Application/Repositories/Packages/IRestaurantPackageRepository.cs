using ECafe.Domain.Entities;
using ECafe.Application.Repository;

namespace ECafe.Application.Repositories.Packages;

public interface IRestaurantPackageRepository : IBaseRepository<RestaurantPackage>
{
    Task AcquireWriteLockAsync(int packageId, CancellationToken token);
}
