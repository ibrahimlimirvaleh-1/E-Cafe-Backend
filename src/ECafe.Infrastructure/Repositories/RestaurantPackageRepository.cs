using ECafe.Application.Repositories.Packages;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories;

public sealed class RestaurantPackageRepository(ECafeDbContext context)
    : BaseRepository<RestaurantPackage>(context), IRestaurantPackageRepository
{
    private const int WriteLockNamespace = -19325;

    /// <summary>Yayım, arxiv və müqaviləyə bağlamanı eyni paket üzrə ardıcıllaşdırır.</summary>
    public Task AcquireWriteLockAsync(int packageId, CancellationToken token)
        => Context.Database.IsNpgsql()
            ? Context.TransactionLocks.LockAdvisoryAsync(WriteLockNamespace, packageId, token)
            : Task.CompletedTask;
}
