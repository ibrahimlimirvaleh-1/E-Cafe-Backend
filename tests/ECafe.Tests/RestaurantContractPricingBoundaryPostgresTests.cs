using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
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
        Assert.Equal(start, before.StartDate);
        Assert.Equal(end, before.EndDate);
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
        Assert.Equal(monthEnd, updated.StartDate);
        Assert.Equal(monthEnd.AddMonths(2), updated.EndDate);
        Assert.Equal(620m, updated.Amount);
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
}
