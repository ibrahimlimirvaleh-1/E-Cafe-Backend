using System.Data;
using ECafe.Application.Repository;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Tests;

/// <summary>Kampaniya testlərinin izolyasiya edilmiş köməkçi resursunu təmin edir.</summary>
internal sealed class RestaurantCampaignTestTransactions(ECafeDbContext db) : IApplicationDbTransactionFactory
{
    /// <summary>Relational testdə həqiqi transaction, sürətli testdə isə yalnız boş resurs sərhədi açır.</summary>
    public Task<IApplicationDbTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        => BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

    /// <summary>İstehsaldakı izolyasiya səviyyəsini PostgreSQL sınağında saxlayır.</summary>
    public async Task<IApplicationDbTransaction> BeginTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken = default)
        => new RestaurantCampaignTestTransaction(db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(isolationLevel, cancellationToken) : null);
}
