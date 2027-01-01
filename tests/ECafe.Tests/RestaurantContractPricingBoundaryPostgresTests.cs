using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Application.Services.RestaurantContract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.RestaurantContract;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task ContractPricingRejectsNonCanonicalQuoteCreateAndEditBeforeWriting()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Pricing date boundary", null, ["orders"], false, 310m), default);
        var released = await catalog.PublishAsync(draft.Id, draft.Revision, default);
        var version = released.CurrentVersion!.Id;
        var end = new DateTime(DateTime.UtcNow.Year + 1, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        var start = end.AddDays(-1);
        var oneSecondStart = end.AddSeconds(-1);
        var service = PackageContractsFor(db);

        var error = await Assert.ThrowsAsync<BadRequestException>(
            () => service.QuoteAsync(1001, new(version, oneSecondStart, end, false), default));
        Assert.Equal(ErrorCode.ContractPricingDatesMustBeUtcMidnight, error.Code);
        await Assert.ThrowsAsync<BadRequestException>(
            () => service.QuoteAsync(1001, new(version, DateTime.SpecifyKind(start, DateTimeKind.Unspecified), end, false), default));
        await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(1001, new()
        {
            PackageVersionId = version, StartDate = oneSecondStart, EndDate = end, ExpectedTotal = 10m
        }));
        Assert.False(await db.RestaurantContracts.AnyAsync(row => row.PackageVersionId == version));

        var quote = await service.QuoteAsync(1001, new(version, start, end, false), default);
        Assert.Equal(new ContractPricingResponse(310m, 10m, 0m, 10m), quote);
        var id = await service.CreateAsync(1001, new()
        {
            PackageVersionId = version, StartDate = start, EndDate = end, ExpectedTotal = 10m
        });
        var before = await db.RestaurantContracts.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal(start.AddHours(-4), before.StartDate);
        Assert.Equal(end.AddHours(-4), before.EndDate);
        Assert.Equal(quote.Total, before.Amount);

        await Assert.ThrowsAsync<BadRequestException>(
            () => service.QuoteAsync(1001, new(0, start, end.AddSeconds(1), false, ContractId: id), default));
        await Assert.ThrowsAsync<BadRequestException>(() => service.UpdateAsync(1001, id, new()
        {
            StartDate = start, EndDate = end.AddSeconds(1), ExpectedTotal = 10m
        }));
        var after = await db.RestaurantContracts.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal(before.FileId, after.FileId);
        Assert.Equal(before.StartDate, after.StartDate);
        Assert.Equal(before.EndDate, after.EndDate);
        Assert.Equal(before.Amount, after.Amount);

        var monthEnd = new DateTime(end.Year, 1, 31, 0, 0, 0, DateTimeKind.Utc);
        var twoMonths = await service.QuoteAsync(1001, new(0, monthEnd, monthEnd.AddMonths(2), false, ContractId: id), default);
        await service.UpdateAsync(1001, id, new()
        {
            StartDate = monthEnd, EndDate = monthEnd.AddMonths(2), ExpectedTotal = twoMonths.Total
        });
        var updated = await db.RestaurantContracts.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal(monthEnd.AddHours(-4), updated.StartDate);
        Assert.Equal(monthEnd.AddMonths(2).AddHours(-4), updated.EndDate);
        Assert.Equal(620m, updated.Amount);

        var response = Assert.Single((await service.GetPagedByRestaurantAsync(1001, new()
        {
            PageNumber = 1, PageSize = 20, EndDateFrom = monthEnd.AddMonths(2), EndDateTo = monthEnd.AddMonths(2)
        })).Items, value => value.Id == id);
        Assert.Equal(monthEnd, response.StartDate);
        Assert.Equal(monthEnd.AddMonths(2), response.EndDate);
        Assert.Equal(updated.StartDate, response.EffectiveStartAt);
        Assert.Equal(updated.EndDate, response.EffectiveEndAt);
    }

    [StockPostgresFact]
    public async Task ContractPricingScheduledActivationStartsAtBakuMidnightWithoutReplacingAnUnexpiredContract()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Midnight test", null, ["orders"], false, 169m), default);
        var version = (await catalog.PublishAsync(draft.Id, draft.Revision, default)).CurrentVersion!.Id;
        var day = new DateTime(DateTime.UtcNow.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var midnight = day.AddHours(-4);
        var clock = new ContractBoundaryClock(midnight.AddSeconds(-1));
        var service = PackageContractsFor(db, clock: clock);
        var previous = await db.RestaurantContracts.SingleAsync(row => row.RestaurantId == 1001);
        previous.EndDate = midnight.AddHours(1);
        await db.SaveChangesAsync();

        var id = await service.CreateAsync(1001, new()
        {
            PackageVersionId = version, StartDate = day, EndDate = day.AddYears(1),
            ExpectedTotal = 2078m, PanoramaAgreed = true, PanoramaCaptureFee = 50m
        });
        var upcoming = await db.RestaurantContracts.SingleAsync(row => row.Id == id);
        upcoming.StatusId = StatusIds.Contract(ContractStatus.OwnerApproved);
        await db.SaveChangesAsync();
        await service.ActivateAsync(1001, id);
        Assert.Equal(StatusIds.Contract(ContractStatus.Scheduled), upcoming.StatusId);
        Assert.Equal(midnight, upcoming.StartDate);
        Assert.Equal(2078m, upcoming.Amount);

        Assert.Equal(0, await service.ActivateDueScheduledContractsAsync(10));
        clock.Now = midnight;
        Assert.Equal(0, await service.ActivateDueScheduledContractsAsync(10));
        Assert.Equal(StatusIds.Contract(ContractStatus.Active), previous.StatusId);

        previous.EndDate = midnight;
        await db.SaveChangesAsync();
        Assert.Equal(1, await service.ActivateDueScheduledContractsAsync(10));
        Assert.Equal(StatusIds.Contract(ContractStatus.Expired), previous.StatusId);
        Assert.Equal(StatusIds.Contract(ContractStatus.Active), upcoming.StatusId);
        Assert.Equal(midnight, upcoming.PackageActivatedAt);
        Assert.Equal(0, await service.ActivateDueScheduledContractsAsync(10));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.QuoteAsync(1001, new(version, day.AddDays(-1), day.AddDays(1), false), default));
    }

    [StockPostgresFact]
    public async Task ContractPricingUnchangedDatesDoNotReschedulePreviouslyStoredPricedDraft()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Existing dates test", null, ["orders"], false, 169m), default);
        var version = (await catalog.PublishAsync(draft.Id, draft.Revision, default)).CurrentVersion!.Id;
        var service = PackageContractsFor(db);
        var start = ContractCalendar.DateToken(DateTime.UtcNow).AddDays(1);
        var end = start.AddMonths(1);
        var id = await service.CreateAsync(1001, new()
        {
            PackageVersionId = version, StartDate = start, EndDate = end, ExpectedTotal = 169m
        });
        var existing = await db.RestaurantContracts.SingleAsync(row => row.Id == id);
        existing.StartDate = start;
        existing.EndDate = end;
        await db.SaveChangesAsync();

        await service.UpdateAsync(1001, id, new() { StartDate = start, EndDate = end, ExpectedTotal = 169m, CommissionPercent = 10 });
        var updated = await db.RestaurantContracts.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal(start, updated.StartDate);
        Assert.Equal(end, updated.EndDate);
        Assert.Equal(10m, updated.CommissionPercent);
    }

    [StockPostgresFact]
    public async Task ContractPricingDoesNotChangeLegacyManualDatesOrAmount()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var original = await db.RestaurantContracts.SingleAsync(row => row.RestaurantId == 1001);
        original.StatusId = StatusIds.Contract(ContractStatus.Draft);
        await db.SaveChangesAsync();
        var start = DateTime.UtcNow.Date.AddDays(1).AddHours(23);
        var end = start.AddDays(4).AddHours(2);
        await PackageContractsFor(db).UpdateAsync(1001, original.Id, new()
        {
            StartDate = start, EndDate = end, Amount = 23.75m
        });
        var updated = await db.RestaurantContracts.AsNoTracking().SingleAsync(row => row.Id == original.Id);
        Assert.Equal(start, updated.StartDate);
        Assert.Equal(end, updated.EndDate);
        Assert.Equal(23.75m, updated.Amount);
        Assert.Null(updated.PackageFee);
    }

    private sealed class ContractBoundaryClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        /// <summary>Aktivləşmə sərhədinin hər iki tərəfini lokal testdə eyni saatla yoxlamağa imkan verir.</summary>
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [StockPostgresFact]
    public async Task ContractPricingEndsPackageAccessAndExpiresExactlyAtBakuMidnightWithoutSuccessor()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Expiry boundary test", null, ["orders"], false, 169m), default);
        var version = (await catalog.PublishAsync(draft.Id, draft.Revision, default)).CurrentVersion!.Id;
        var day = new DateTime(DateTime.UtcNow.Year + 1, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = day.AddMonths(1).AddHours(-4);
        var clock = new ContractBoundaryClock(day.AddHours(-4));
        var service = PackageContractsFor(db, clock: clock);
        var id = await service.CreateAsync(1001, new()
        {
            PackageVersionId = version, StartDate = day, EndDate = day.AddMonths(1),
            ExpectedTotal = 169m, FloorPlanIncluded = true, PanoramaAgreed = true
        });
        var current = await db.RestaurantContracts.SingleAsync(row => row.Id == id);
        current.StatusId = StatusIds.Contract(ContractStatus.OwnerApproved);
        await db.SaveChangesAsync();
        await service.ActivateAsync(1001, id);
        Assert.Equal(end, current.EndDate);

        var access = PackageAccessFixture.For(db, clock);
        var repo = new RestaurantContractRepository(db, clock);
        var restaurant = new RestaurantRepository(db, clock);
        clock.Now = end.AddSeconds(-1);
        Assert.True(await access.AllowsNewOrdersAsync(1001, default));
        Assert.True(await access.AllowsFloorPlanAsync(1001, default));
        Assert.True(await access.AllowsPanoramaAsync(1001, default));
        Assert.True(await repo.HasActiveContractAsync(1001));
        Assert.Equal(id, (await repo.GetActiveByRestaurantAsync(1001))!.Id);
        Assert.True(await restaurant.HasRestaurantActiveContractAsync(1001));
        Assert.NotNull(await restaurant.GetPublicRestaurantInfoAsync(1001));
        Assert.DoesNotContain(await repo.GetExpiredActiveContractsAsync(clock.Now.UtcDateTime, 10), row => row.Id == id);

        clock.Now = end;
        Assert.False(await access.AllowsNewOrdersAsync(1001, default));
        Assert.False(await access.AllowsFloorPlanAsync(1001, default));
        Assert.False(await access.AllowsPanoramaAsync(1001, default));
        Assert.False(await repo.HasActiveContractAsync(1001));
        Assert.Null(await repo.GetActiveByRestaurantAsync(1001));
        Assert.False(await restaurant.HasRestaurantActiveContractAsync(1001));
        Assert.Null(await restaurant.GetPublicRestaurantInfoAsync(1001));
        Assert.DoesNotContain(await restaurant.GetActiveRestaurants().ToListAsync(), row => row.Id == 1001);
        Assert.Contains(await repo.GetExpiredActiveContractsAsync(end, 10), row => row.Id == id);
        Assert.Equal(1, await service.ExpireActiveContractsAsync(10));
        Assert.Equal(StatusIds.Contract(ContractStatus.Expired), current.StatusId);
        Assert.Equal(0, await service.ExpireActiveContractsAsync(10));
        Assert.Equal(0, await service.ActivateDueScheduledContractsAsync(10));
    }

    [StockPostgresFact]
    public async Task ContractPricingExactBakuMidnightExpiresPredecessorAndActivatesSuccessorOnce()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var setup = fixture.Context();
        var catalog = PackageCatalogFor(setup);
        var orders = await catalog.CreateAsync(new("Ending fixture", null, ["orders"], false, 169m), default);
        var baseOnly = await catalog.CreateAsync(new("Next fixture", null, [], false, 59m), default);
        var outgoing = (await catalog.PublishAsync(orders.Id, orders.Revision, default)).CurrentVersion!.Id;
        var incoming = (await catalog.PublishAsync(baseOnly.Id, baseOnly.Revision, default)).CurrentVersion!.Id;
        var start = new DateTime(DateTime.UtcNow.Year + 1, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var next = start.AddMonths(1);
        var clock = new ContractBoundaryClock(start.AddHours(-4));
        var service = PackageContractsFor(setup, clock: clock);
        var predecessor = await service.CreateAsync(1001, new()
        {
            PackageVersionId = outgoing, StartDate = start, EndDate = next, ExpectedTotal = 169m
        });
        var successor = await service.CreateAsync(1001, new()
        {
            PackageVersionId = incoming, StartDate = next, EndDate = next.AddMonths(1), ExpectedTotal = 59m
        });
        foreach (var contract in await setup.RestaurantContracts.Where(row => row.Id == predecessor || row.Id == successor).ToListAsync())
            contract.StatusId = StatusIds.Contract(ContractStatus.OwnerApproved);
        await setup.SaveChangesAsync();
        await service.ActivateAsync(1001, predecessor);
        await service.ActivateAsync(1001, successor);

        var cutoff = next.AddHours(-4);
        clock.Now = cutoff.AddSeconds(-1);
        Assert.True(await PackageAccessFixture.For(setup, clock).AllowsNewOrdersAsync(1001, default));
        Assert.Equal(0, await service.ActivateDueScheduledContractsAsync(10));
        clock.Now = cutoff;
        await using var expiry = fixture.Context();
        await using var activation = fixture.Context();
        var results = await Task.WhenAll(PackageContractsFor(expiry, clock: clock).ExpireActiveContractsAsync(10),
            PackageContractsFor(activation, clock: clock).ActivateDueScheduledContractsAsync(10));
        Assert.Equal(1, results[1]);

        await using var read = fixture.Context();
        var before = await read.RestaurantContracts.SingleAsync(row => row.Id == predecessor);
        Assert.Equal(StatusIds.Contract(ContractStatus.Expired), before.StatusId);
        Assert.Equal(cutoff, before.EndDate);
        var active = (await new RestaurantContractRepository(read, clock).GetActiveByRestaurantAsync(1001))!;
        Assert.Equal(successor, active.Id);
        Assert.Equal(cutoff, active.PackageActivatedAt);
        Assert.False(await PackageAccessFixture.For(read, clock).AllowsNewOrdersAsync(1001, default));
        var reread = PackageContractsFor(read, clock: clock);
        Assert.Equal(0, await reread.ExpireActiveContractsAsync(10));
        Assert.Equal(0, await reread.ActivateDueScheduledContractsAsync(10));
    }
}
