using System.Data;
using System.Security.Claims;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Repository;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.Reservation;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task ProductOfferPgPackageDowngradeKeepsConsentHistoryAndUuidReplayButBlocksNewQuotes()
    {
        await using var f = await ProductOfferDatabaseAsync();
        await using var db = f.Context();
        await DReplacePackageAsync(db, PackageModule.Orders);
        var service = ProductOfferService(db);
        var quoteRequest = new CreateReservationProductQuoteRequest(Guid.NewGuid(), 1, 0, []);
        var offer = (await service.QuoteAsync(2001, quoteRequest, default)).Context.Offer!;
        var consentRequest = new AcceptReservationProductOfferRequest(Guid.NewGuid(), offer.Id, offer.Revision, true);
        var accepted = (await service.AcceptAsync(2001, consentRequest, default)).Consent;
        await DReplacePackageAsync(db, PackageModule.None);

        var blocked = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.QuoteAsync(2001, new(Guid.NewGuid(), 1, offer.Revision, []), default));
        Assert.Equal(409, blocked.StatusCode);
        Assert.Equal(ErrorCode.PackageModuleUnavailable, blocked.Code);

        var current = await service.GetAsync(2001, null, ReservationOfferAudience.Customer, default);
        Assert.True(current.Available);
        Assert.False(current.CanRequestQuote);
        Assert.False(current.CanConsent);
        Assert.True(current.ConsentCurrent);
        Assert.Equal(nameof(ErrorCode.PackageModuleUnavailable), current.UnavailableReasonCode);
        Assert.NotNull(current.Consent);
        Assert.Equal(accepted.Id, current.Consent.Id);
        Assert.Equal(accepted.AcceptedAt, current.Consent.AcceptedAt);
        Assert.Equal(accepted.Items.ToArray(), current.Consent.Items.ToArray());
        var history = Assert.Single((await service.HistoryAsync(2001, null,
            ReservationOfferAudience.Customer, 1, 10, default)).Items);
        Assert.Equal(accepted.Id, history.Consent.Id);
        Assert.True(history.IsCurrent);

        Assert.Equal(offer.Id, (await service.QuoteRequestAsync(2001, quoteRequest.RequestId, default)).AppliedOfferId);
        Assert.Equal(offer.Id, (await service.QuoteAsync(2001, quoteRequest, default)).AppliedOfferId);
        Assert.Equal(accepted.Id, (await service.ConsentRequestAsync(2001, consentRequest.RequestId, default)).Consent.Id);
        Assert.Equal(accepted.Id, (await service.AcceptAsync(2001, consentRequest, default)).Consent.Id);
        Assert.Equal(ErrorCode.ProductOfferRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.QuoteAsync(2001, quoteRequest with { ExpectedOfferRevision = offer.Revision }, default))).Code);
        Assert.Equal(ErrorCode.ProductOfferRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.AcceptAsync(2001, consentRequest with { ExpectedOfferRevision = offer.Revision + 1 }, default))).Code);
        Assert.Equal(1, await db.ReservationProductOffers.CountAsync());
        Assert.Equal(1, await db.ReservationProductConsents.CountAsync());
        await AssertProductOfferSideEffectsAsync(db);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgPackageDowngradeBlocksFreshConsentForExistingUnacceptedQuote()
    {
        await using var f = await ProductOfferDatabaseAsync();
        await using var db = f.Context();
        await DReplacePackageAsync(db, PackageModule.Orders);
        var service = ProductOfferService(db);
        var quote = (await service.QuoteAsync(2001, new(Guid.NewGuid(), 1, 0, []), default)).Context;
        Assert.True(quote.CanConsent);
        var offer = quote.Offer!;
        await DReplacePackageAsync(db, PackageModule.None);

        var blocked = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default));
        Assert.Equal(409, blocked.StatusCode);
        Assert.Equal(ErrorCode.PackageModuleUnavailable, blocked.Code);
        var current = await service.GetAsync(2001, null, ReservationOfferAudience.Customer, default);
        Assert.Equal(offer.Id, current.Offer!.Id);
        Assert.False(current.CanConsent);
        Assert.Null(current.Consent);
        Assert.Empty(await db.ReservationProductConsents.ToListAsync());
        await AssertProductOfferSideEffectsAsync(db);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgAcceptedOfferCannotGainAnotherLineThroughBoolSave()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using (var accept = f.Context())
            await ProductOfferService(accept).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        await using (var append = f.Context())
        {
            append.ReservationProductOfferLines.Add(new ReservationProductOfferLine { OfferId = offer.Id, ItemId = 1002,
                Name = "Injected", CurrentName = "Injected", Quantity = 1, InitialUnitPrice = 1, CurrentUnitPrice = 1,
                Availability = "available", Included = true, CatalogVersion = "review" });
            await Assert.ThrowsAsync<InvalidOperationException>(() => append.SaveChangesAsync(false));
        }
        await using var read = f.Context();
        Assert.Equal(1, await read.ReservationProductOfferLines.CountAsync());
        var context = await ProductOfferService(read).GetAsync(2001, null, ReservationOfferAudience.Customer, default);
        Assert.True(context.ConsentCurrent);
        Assert.Equal(offer.Total, context.Consent!.Total);
        Assert.Single(context.Consent.Items);
        await AssertProductOfferSideEffectsAsync(read);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgSameQuoteRequestReplaysOneImmutableOffer()
    {
        await using var f = await ProductOfferDatabaseAsync();
        await using var a = f.Context();
        await using var b = f.Context();
        var body = new CreateReservationProductQuoteRequest(Guid.NewGuid(), 1, 0, []);
        var rows = await Task.WhenAll(ProductOfferService(a).QuoteAsync(2001, body, default), ProductOfferService(b).QuoteAsync(2001, body, default))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(rows[0].AppliedOfferId, rows[1].AppliedOfferId);
        await using var read = f.Context();
        Assert.Equal(1, await read.ReservationProductOffers.CountAsync());
        Assert.Equal(1, await read.ReservationProductOfferLines.CountAsync());
        Assert.True((await ProductOfferService(read).GetAsync(2001, null, ReservationOfferAudience.Customer, default)).Offer!.TermsCurrent);
        await AssertProductOfferSideEffectsAsync(read);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgTwoQuoteIntentsWithTheSameBaselineHaveOneWinner()
    {
        await using var f = await ProductOfferDatabaseAsync();
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TryQuoteAsync(ProductOfferService(a), new(Guid.NewGuid(), 1, 0, [])),
            TryQuoteAsync(ProductOfferService(b), new(Guid.NewGuid(), 1, 0, [1001]))).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, row => row is null);
        Assert.Equal(ErrorCode.ProductOfferChanged, Assert.Single(results.OfType<BaseException>()).Code);
        await using var read = f.Context();
        Assert.Equal(1, await read.ReservationProductOffers.CountAsync());
    }

    [StockPostgresFact]
    public async Task ProductOfferPgSameConsentRequestDoesNotDuplicateTheConsent()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var body = new AcceptReservationProductOfferRequest(Guid.NewGuid(), offer.Id, offer.Revision, true);
        var rows = await Task.WhenAll(ProductOfferService(a).AcceptAsync(2001, body, default), ProductOfferService(b).AcceptAsync(2001, body, default))
            .WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(rows[0].Consent.Id, rows[1].Consent.Id);
        await using var read = f.Context();
        Assert.Equal(1, await read.ReservationProductConsents.CountAsync());
        await AssertProductOfferSideEffectsAsync(read);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgDifferentConsentRequestsCannotAcceptTheSameOfferTwice()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TryConsentAsync(ProductOfferService(a), new(Guid.NewGuid(), offer.Id, offer.Revision, true)),
            TryConsentAsync(ProductOfferService(b), new(Guid.NewGuid(), offer.Id, offer.Revision, true))).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(results, row => row is null);
        Assert.Equal(ErrorCode.ProductOfferAlreadyConsented, Assert.Single(results.OfType<BaseException>()).Code);
        await using var read = f.Context();
        Assert.Equal(1, await read.ReservationProductConsents.CountAsync());
    }

    [StockPostgresFact]
    public async Task ProductOfferPgPriceCommittedWhileAcceptanceWaitsIsRejectedAsStale()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using var edit = f.Context();
        await using var tx = await edit.Database.BeginTransactionAsync();
        (await edit.Items.SingleAsync()).BasePrice = 4;
        await edit.SaveChangesAsync();
        await using var accept = f.Context();
        var pending = ProductOfferService(accept).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        await Task.Delay(100);
        Assert.False(pending.IsCompleted);
        await tx.CommitAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(ErrorCode.ProductOfferChanged, error.Code);
        await using var read = f.Context();
        Assert.Empty(await read.ReservationProductConsents.ToListAsync());
        Assert.False((await ProductOfferService(read).GetAsync(2001, null, ReservationOfferAudience.Customer, default)).Offer!.TermsCurrent);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgCatalogCannotChangeUntilTheConsentTransactionCommits()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using var accept = f.Context();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new Mock<IApplicationDbTransactionFactory>();
        factory.Setup(row => row.BeginTransactionAsync(IsolationLevel.ReadCommitted, It.IsAny<CancellationToken>())).Returns(async () =>
        {
            var transaction = await accept.Database.BeginTransactionAsync();
            var wrapper = new Mock<IApplicationDbTransaction>();
            wrapper.Setup(row => row.CommitAsync(It.IsAny<CancellationToken>())).Returns(async () =>
            {
                reached.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(15));
                await transaction.CommitAsync();
            });
            wrapper.Setup(row => row.DisposeAsync()).Returns(() => transaction.DisposeAsync());
            return wrapper.Object;
        });
        var pending = ProductOfferService(accept, factory.Object).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        bool wasBlocked;
        Task write;
        await using var editor = f.Context();
        try
        {
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            (await editor.Items.SingleAsync()).BasePrice = 4;
            write = editor.SaveChangesAsync();
            await Task.Delay(100);
            wasBlocked = !write.IsCompleted;
        }
        finally { release.TrySetResult(); }
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(15));
        await write.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(wasBlocked);
        Assert.True(result.Context.ConsentCurrent);
        await using var read = f.Context();
        var current = await ProductOfferService(read).GetAsync(2001, null, ReservationOfferAudience.Customer, default);
        Assert.False(current.ConsentCurrent);
        Assert.Equal(result.Consent.Id, current.Consent!.Id);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgQuoteAndAllItsLinesRollbackAsOneUnit()
    {
        await using var f = await ProductOfferDatabaseAsync();
        await using (var schema = f.Context())
            await schema.Database.ExecuteSqlRawAsync("ALTER TABLE ops.reservation_product_offer_lines ADD CONSTRAINT test_reject_quote_line CHECK (quantity < 0)");
        await using (var write = f.Context())
            await Assert.ThrowsAsync<DbUpdateException>(() => ProductOfferService(write).QuoteAsync(2001, new(Guid.NewGuid(), 1, 0, []), default));
        await using var read = f.Context();
        Assert.Empty(await read.ReservationProductOffers.ToListAsync());
        Assert.Empty(await read.ReservationProductOfferLines.ToListAsync());
        await AssertProductOfferSideEffectsAsync(read);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgConsentFailureLeavesOfferAndAHistoryUnchanged()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using (var schema = f.Context())
            await schema.Database.ExecuteSqlRawAsync("ALTER TABLE ops.reservation_product_consents ADD CONSTRAINT test_reject_consent CHECK (actor_user_id <> 1001)");
        await using (var write = f.Context())
            await Assert.ThrowsAsync<DbUpdateException>(() => ProductOfferService(write).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default));
        await using var read = f.Context();
        Assert.Empty(await read.ReservationProductConsents.ToListAsync());
        Assert.Equal(1, await read.ReservationProductOffers.CountAsync());
        await AssertProductOfferSideEffectsAsync(read);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgArrivalRemovedAfterWaitingCannotBeConfirmed()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using var block = f.Context();
        await using var transaction = await block.Database.BeginTransactionAsync();
        await new TableRepository(block).AcquireReservationLockAsync(1001, 1001);
        await using var accept = f.Context();
        var pending = ProductOfferService(accept).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        (await block.Reservations.SingleAsync()).ArrivedAt = null;
        await block.SaveChangesAsync();
        await transaction.CommitAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(ErrorCode.ProductOfferArrivalRequired, error.Code);
    }

    [StockPostgresFact]
    public async Task ProductOfferPgPriceAbaDoesNotReviveAnOlderConsent()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var offer = await ProductQuoteAsync(f);
        await using (var accept = f.Context())
            await ProductOfferService(accept).AcceptAsync(2001, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        await using (var editor = f.Context())
        {
            var product = await editor.Items.SingleAsync();
            product.BasePrice++;
            await editor.SaveChangesAsync();
            product.BasePrice--;
            await editor.SaveChangesAsync();
        }
        await using var read = f.Context();
        Assert.False((await ProductOfferService(read).GetAsync(2001, null, ReservationOfferAudience.Customer, default)).ConsentCurrent);
        Assert.Equal(1, await read.ReservationProductConsents.CountAsync());
    }

    [StockPostgresFact]
    public async Task ProductOfferPgMigrationDoesNotRewriteExistingReservationsOrdersOrInventory()
    {
        await using var f = await ProductOfferDatabaseAsync();
        await using var db = f.Context();
        var migration = new ECafe.Infrastructure.Migrations.ReservationProductOffers();
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(new ECafe.Infrastructure.Migrations.ReservationOrderConversions().DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Empty(await db.ReservationProductOffers.ToListAsync());
        Assert.Empty(await db.ReservationProductConsents.ToListAsync());
        await AssertProductOfferSideEffectsAsync(db);
    }

    /// <summary>A fixture-nin GUID-li lokal DB-sine yalniz faktiki gelis ve deterministik 24-saatliq test is intervali elave edir.</summary>
    private static async Task<Database> ProductOfferDatabaseAsync()
    {
        var fixture = await SelectionDatabaseAsync();
        await using var db = fixture.Context();
        var row = await db.Reservations.SingleAsync();
        row.ArrivedAt = DateTime.UtcNow;
        row.ReservedAt = DateTime.UtcNow;
        var restaurant = await db.Restaurants.SingleAsync();
        restaurant.TimeZone = "UTC";
        foreach (var day in Enum.GetValues<DayOfWeek>())
            restaurant.WorkingHours.Add(new RestaurantWorkingHour { DayOfWeek = day, OpensAt = TimeOnly.MinValue, ClosesAt = TimeOnly.MinValue, CloseDayOffset = 1 });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Real repository ve row/advisory locks, yalniz saxta musteri principal/session ile isleyir.</summary>
    private static ReservationProductOfferManager ProductOfferService(ECafeDbContext db, IApplicationDbTransactionFactory? transactions = null,
        IHttpContextAccessor? requestAccessor = null, TimeProvider? clock = null)
    {
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, "1001"),
            new(ClaimTypes.Role, "5"), new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "selection-device")], "test")) };
        var accessor = requestAccessor ?? Mock.Of<IHttpContextAccessor>(value => value.HttpContext == http);
        var restaurants = new RestaurantRepository(db);
        var sessions = new UserRefreshTokenRepository(db);
        var users = new UserRepository(db);
        var permissions = new BaseRepository<RolePermission>(db);
        var selectionAccess = new ReservationSelectionAccess(users, sessions, permissions, restaurants, accessor, TimeProvider.System);
        var access = new ReservationProductOfferAccess(selectionAccess, users, sessions, permissions, accessor, TimeProvider.System);
        var menu = new ItemRepository(db);
        return new(new ReservationRepository(db), restaurants, new TableRepository(db), menu, new BaseRepository<ReservationSelectionRevision>(db),
            new BaseRepository<ReservationProductOffer>(db), new BaseRepository<ReservationProductConsent>(db), selectionAccess, access,
            new ReservationProductOfferTerms(menu), transactions ?? new Transactions(db), clock ?? TimeProvider.System,
            PackageAccessFixture.For(db, clock));
    }

    /// <summary>Her testin ilkin current quote-sini yaradir; canli rezervasiya yoxdur.</summary>
    private static async Task<ReservationProductOfferResponse> ProductQuoteAsync(Database fixture)
    {
        await using var db = fixture.Context();
        return (await ProductOfferService(db).QuoteAsync(2001, new(Guid.NewGuid(), 1, 0, []), default)).Context.Offer!;
    }

    /// <summary>Teklif ve raziliq yalniz yeni B cedvellerine yazmalidir; A/depozit/Order/stok invariantlarini yoxlayir.</summary>
    private static async Task AssertProductOfferSideEffectsAsync(ECafeDbContext db)
    {
        Assert.Equal(1, await db.ReservationSelectionRevisions.CountAsync());
        Assert.Equal(1, await db.ReservationSelectionLines.CountAsync());
        Assert.Equal(2, await db.Orders.CountAsync());
        Assert.Equal(5m, (await db.Reservations.SingleAsync()).DepositAmount);
        Assert.Equal(1m, (await db.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await db.Payments.ToListAsync());
        Assert.Empty(await db.InventoryMovements.ToListAsync());
    }

    /// <summary>Paralel quote baseline konfliktini gizletmeden test neticesine qaytarir.</summary>
    private static async Task<BaseException?> TryQuoteAsync(ReservationProductOfferManager service, CreateReservationProductQuoteRequest body)
    {
        try { await service.QuoteAsync(2001, body, default); return null; }
        catch (BaseException error) { return error; }
    }

    /// <summary>Paralel consent unique konfliktini yalniz gozlənilən biznes xetasi kimi toplayir.</summary>
    private static async Task<BaseException?> TryConsentAsync(ReservationProductOfferManager service, AcceptReservationProductOfferRequest body)
    {
        try { await service.AcceptAsync(2001, body, default); return null; }
        catch (BaseException error) { return error; }
    }
}
