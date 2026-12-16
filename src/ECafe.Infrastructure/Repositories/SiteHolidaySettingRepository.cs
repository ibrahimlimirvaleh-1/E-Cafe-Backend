using ECafe.Application.Repositories;
using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories;

public sealed class SiteHolidaySettingRepository(ECafeDbContext context) : BaseRepository<SiteHolidaySetting>(context), ISiteHolidaySettingRepository
{
    private const int WriteLockNamespace = -19300;

    /// <summary>Boş bazada ilk iki save-i də eyni qlobal açarda ardıcıllaşdırır; restoran və kampaniya kilidlərini istifadə etmir.</summary>
    public Task AcquireWriteLockAsync(CancellationToken token)
        => Context.Database.IsNpgsql() ? Context.TransactionLocks.LockAdvisoryAsync(WriteLockNamespace, SiteHolidayPolicy.SingletonId, token) : Task.CompletedTask;
}
