using ECafe.Application.Repositories.Restaurant;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Repositories.Restaurant;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task PublicReadPerformanceDepositFilterRunsBeforePagingWithoutMaterializingMenu()
    {
        await using var database = await Database.CreateAsync(0);
        await using (var seed = new PublicRestaurantCatalogFixture(database.Context()))
            await seed.SeedAsync();
        var probe = new PublicReadProbe();
        await using var f = new PublicRestaurantCatalogFixture(database.Context(probe: probe));
        var oldCandidates = await new RestaurantRepository(f.Db).GetActiveRestaurants()
            .Select(row => row.Id).ToListAsync();
        probe.Commands.Clear();
        var page = await f.ListAsync(new(MaxDepositAmount: 20), date: PublicRestaurantCatalogFixture.Today, size: 1);
        Assert.Equal(3, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(0, probe.Entities.GetValueOrDefault(nameof(Category)));
        Assert.Equal(0, probe.Entities.GetValueOrDefault(nameof(Item)));
        Assert.Contains(probe.Commands, sql => sql.Contains("LIMIT") && sql.Contains("COALESCE"));
        Assert.DoesNotContain(probe.Commands, sql => sql.Contains("JOIN menu.items") || sql.Contains("JOIN menu.categories"));
        Console.WriteLine($"B2: old deposit candidate IDs={oldCandidates.Count}, SQL filtered total={page.TotalCount}, returned page={page.Items.Count}; no Category/Item materialization; paged candidate SQL uses COALESCE + LIMIT.");
    }

    [StockPostgresFact]
    public async Task PublicReadPerformanceSeparatesMenuAndTablesAndDoesNotMaterializeClosedSessions()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = database.Context())
        {
            seed.RestaurantContracts.Add(new() { RestaurantId = 1001, ContractNumber = "PERF", StatusId = StatusIds.Contract(ContractStatus.Active) });
            for (var i = 0; i < 80; i++) seed.TableSessions.Add(new() { RestaurantId = 1001, TableId = 1001,
                StatusId = StatusIds.TableSession(TableSessionStatus.Closed), OpenedAt = DateTime.UtcNow.AddDays(-2), ClosedAt = DateTime.UtcNow.AddDays(-1) });
            seed.TableSessions.Add(new() { RestaurantId = 1001, TableId = 1001, StatusId = StatusIds.TableSession(TableSessionStatus.Open), OpenedAt = DateTime.UtcNow });
            await seed.SaveChangesAsync();
        }
        var before = new PublicReadProbe();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await using (var baseline = database.Context(probe: before))
            await baseline.Restaurants.AsNoTracking().Where(row => row.Id == 1001)
                .Include(row => row.RestaurantGroup).Include(row => row.Files).Include(row => row.WorkingHours)
                .Include(row => row.Tables).ThenInclude(row => row.TableSessions)
                .Include(row => row.Categories).ThenInclude(row => row.Items).ThenInclude(row => row.File)
                .Include(row => row.UserRestaurants).ThenInclude(row => row.User).ThenInclude(row => row.Role)
                .Include(row => row.UserRestaurants).ThenInclude(row => row.User).ThenInclude(row => row.File)
                .AsSplitQuery().SingleAsync();
        var baselineMs = watch.Elapsed.TotalMilliseconds;
        var menuProbe = new PublicReadProbe();
        watch.Restart();
        await using (var menu = database.Context(probe: menuProbe))
        {
            var read = await new RestaurantRepository(menu).GetPublicRestaurantInfoAsync(1001, PublicRestaurantReadScope.Menu);
            Assert.Equal("Meal", Assert.Single(Assert.Single(read!.Categories).Items).Name);
        }
        var menuMs = watch.Elapsed.TotalMilliseconds;
        var tableProbe = new PublicReadProbe();
        watch.Restart();
        await using (var tables = database.Context(probe: tableProbe))
        {
            var read = await new RestaurantRepository(tables).GetPublicRestaurantInfoAsync(1001, PublicRestaurantReadScope.Tables);
            Assert.Single(read!.Tables.SelectMany(row => row.TableSessions));
        }
        var tablesMs = watch.Elapsed.TotalMilliseconds;
        Assert.Equal(81, before.UniqueEntities.GetValueOrDefault(nameof(TableSession)));
        Assert.Equal(0, menuProbe.UniqueEntities.GetValueOrDefault(nameof(TableSession)));
        Assert.Equal(1, tableProbe.UniqueEntities.GetValueOrDefault(nameof(TableSession)));
        Assert.Equal(0, menuProbe.Entities.GetValueOrDefault(nameof(User)));
        Assert.Equal(0, tableProbe.Entities.GetValueOrDefault(nameof(Item)));
        Assert.True(menuProbe.Commands.Count < before.Commands.Count);
        Assert.True(tableProbe.Commands.Count < before.Commands.Count);
        Console.WriteLine($"B1: SQL baseline={before.Commands.Count}, menu={menuProbe.Commands.Count}, tables={tableProbe.Commands.Count}; unique sessions 81 -> menu0/tables1; EF session instances {before.Entities.GetValueOrDefault(nameof(TableSession))} -> menu{menuProbe.Entities.GetValueOrDefault(nameof(TableSession))}/tables{tableProbe.Entities.GetValueOrDefault(nameof(TableSession))}");
        Console.WriteLine(FormattableString.Invariant($"B1 single cold local read elapsed ms: baseline={baselineMs:F1}, menu={menuMs:F1}, tables={tablesMs:F1}; not a production capacity or warm p95 benchmark"));
    }
}
