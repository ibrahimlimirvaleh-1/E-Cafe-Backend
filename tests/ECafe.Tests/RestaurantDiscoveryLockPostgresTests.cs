using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discovery104ConcurrentDraftContractInsertsKeepBothTransactionsAndOneLifetimeDiscovery(bool initiallyActive)
    {
        await using var fixture = await Database.CreateAsync();
        await using (var setup = fixture.Context())
        {
            (await setup.Restaurants.SingleAsync()).IsActive = initiallyActive;
            await setup.SaveChangesAsync();
            await setup.Database.ExecuteSqlRawAsync(RestaurantDiscovery104Sql.InstallSql);
        }

        await using (var first = fixture.Context())
        await using (var second = fixture.Context())
        await using (var firstTransaction = await first.Database.BeginTransactionAsync())
        await using (var secondTransaction = await second.Database.BeginTransactionAsync())
        {
            // Iki FK yoxlamasinin trigger-e catmazdan evvel ala bildiyi uyumlu parent kilidlerini deterministik saxlayir.
            await first.Database.ExecuteSqlRawAsync("SELECT id FROM core.restaurants WHERE id = 1001 FOR KEY SHARE");
            await second.Database.ExecuteSqlRawAsync("SELECT id FROM core.restaurants WHERE id = 1001 FOR KEY SHARE");
            first.RestaurantContracts.Add(new RestaurantContract
            {
                RestaurantId = 1001, ContractNumber = "discovery-concurrent-first", StartDate = DateTime.UtcNow.AddDays(-1),
                StatusId = 6001, PaymentPolicyId = 1
            });
            second.RestaurantContracts.Add(new RestaurantContract
            {
                RestaurantId = 1001, ContractNumber = "discovery-concurrent-second", StartDate = DateTime.UtcNow.AddDays(-1),
                StatusId = 6001, PaymentPolicyId = 1
            });
            await Task.WhenAll(SaveDiscoveryContractAsync(first, firstTransaction), SaveDiscoveryContractAsync(second, secondTransaction))
                .WaitAsync(TimeSpan.FromSeconds(25));
        }

        await using var read = fixture.Context();
        var contracts = await read.RestaurantContracts.OrderBy(row => row.ContractNumber).ToListAsync();
        Assert.Equal(2, contracts.Count);
        Assert.Empty(await read.RestaurantDiscoveries.ToListAsync());
        (await read.Restaurants.SingleAsync()).IsActive = true;
        contracts[0].StatusId = 6003;
        await read.SaveChangesAsync();
        var firstPublication = await read.RestaurantDiscoveries.AsNoTracking().SingleAsync();
        contracts[0].StatusId = 6001;
        await read.SaveChangesAsync();
        contracts[1].StatusId = 6003;
        await read.SaveChangesAsync();
        (await read.Restaurants.SingleAsync()).IsActive = false;
        await read.SaveChangesAsync();
        (await read.Restaurants.SingleAsync()).IsActive = true;
        await read.SaveChangesAsync();
        var lastPublication = await read.RestaurantDiscoveries.AsNoTracking().SingleAsync();
        Assert.Equal(firstPublication.PublishedAt, lastPublication.PublishedAt);
        Assert.Equal(firstPublication.AudienceMaxUserId, lastPublication.AudienceMaxUserId);
        Assert.Empty(await read.Notifications.ToListAsync());
    }

    /// <summary>Birlesmis gozlemeden evvel her writer-in oz kilidlerini commit ile buraxir; diger yazini test baryerinde saxlamir.</summary>
    private static async Task SaveDiscoveryContractAsync(ECafeDbContext context, IDbContextTransaction transaction)
    {
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
