using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationProductOfferTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoolSaveOverloadsCannotChangeAnAcceptedConsent(bool asynchronous)
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        (await f.Db.ReservationProductConsents.SingleAsync()).ActorUserId = 3;
        if (asynchronous) await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync(false));
        else Assert.Throws<InvalidOperationException>(() => f.Db.SaveChanges(false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoolSaveOverloadsCannotAppendToAnAcceptedOffer(bool asynchronous)
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        f.Db.ChangeTracker.Clear();
        f.Db.ReservationProductOfferLines.Add(new ReservationProductOfferLine { OfferId = offer.Id, ItemId = 999,
            Name = "Injected", CurrentName = "Injected", Quantity = 1, InitialUnitPrice = 1, CurrentUnitPrice = 1,
            Availability = "available", Included = true, CatalogVersion = "test" });
        if (asynchronous) await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync(false));
        else Assert.Throws<InvalidOperationException>(() => f.Db.SaveChanges(false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PersistedOfferCannotGainLinesEvenWhenParentIsNotTracked(bool trackedParent)
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        f.Db.ChangeTracker.Clear();
        if (trackedParent) await f.Db.ReservationProductOffers.SingleAsync();
        f.Db.ReservationProductOfferLines.Add(new ReservationProductOfferLine { OfferId = offer.Id, ItemId = 999,
            Name = "Injected", CurrentName = "Injected", Quantity = 1, InitialUnitPrice = 1, CurrentUnitPrice = 1,
            Availability = "available", Included = true, CatalogVersion = "test" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
        f.Db.ChangeTracker.Clear();
        var stored = await Read(f);
        Assert.Equal(offer.Items.Count, stored.Offer!.Items.Count);
        Assert.Equal(offer.Total, stored.Consent!.Total);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaiterAssignmentAndOpenSessionAreRecheckedAfterReadingTerms(bool close)
    {
        await using var f = new ReservationProductOfferFixture();
        await Quote(f);
        f.Db.UserRestaurants.Add(new UserRestaurant { Id = 2, UserId = 3, RestaurantId = 1, RoleId = 4, IsActive = true });
        f.Db.RolePermissions.Add(new RolePermission { RoleId = 4, PermissionId = (int)PermissionCode.RecordReservationArrival });
        f.Db.TableSessions.Add(new TableSession { Id = 1, RestaurantId = 1, ReservationId = 100, TableId = 1, CustomerUserId = 1,
            WaiterUserId = 3, OpenedAt = DateTime.UtcNow, StatusId = StatusIds.TableSession(TableSessionStatus.Open) });
        await f.Db.SaveChangesAsync();
        f.SignIn(3, 5);
        f.Http.Request.Headers[ECafe.Shared.Http.RequestHeaderNames.ActiveRoleId] = "4";
        f.AtServiceIntervalRead = async () =>
        {
            var session = await f.Db.TableSessions.SingleAsync();
            if (close) session.ClosedAt = DateTime.UtcNow;
            else session.WaiterUserId = 2;
            await f.Db.SaveChangesAsync();
        };
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(100, 1, ReservationOfferAudience.AssignedWaiter, default));
    }

    [Fact]
    public async Task ArrivalIsRequiredAndGetDoesNotGenerateAnOfferOrConsent()
    {
        await using var f = new ReservationProductOfferFixture();
        (await f.Db.Reservations.SingleAsync()).ArrivedAt = null;
        await f.Db.SaveChangesAsync();
        var context = await Read(f);
        Assert.False(context.ArrivalConfirmed);
        Assert.False(context.Available);
        Assert.False(context.CanRequestQuote);
        Assert.Null(context.Offer);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Quote(f));
        Assert.Equal(ErrorCode.ProductOfferArrivalRequired, error.Code);
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.HistoryAsync(100, null, ReservationOfferAudience.Customer, 1, 20, default));
        Assert.Empty(await f.Db.ReservationProductOffers.ToListAsync());
        Assert.Empty(await f.Db.ReservationProductConsents.ToListAsync());
    }

    [Theory]
    [InlineData(12, 0)]
    [InlineData(15, 6)]
    [InlineData(10, -4)]
    public async Task AllPriceChangesIncludingUnchangedNeedExplicitWholeOfferConsent(decimal price, decimal difference)
    {
        await using var f = new ReservationProductOfferFixture();
        (await f.Db.Items.SingleAsync(row => row.Id == 10)).BasePrice = price;
        (await f.Db.Items.SingleAsync(row => row.Id == 11)).BasePrice = 7;
        await f.Db.SaveChangesAsync();
        var quote = await Quote(f);
        var offer = quote.Context.Offer!;
        Assert.Equal(1, quote.AppliedOfferRevision);
        Assert.Equal(31 + difference, offer.Total);
        Assert.Equal(difference, offer.PriceDifference);
        Assert.Equal(31, offer.InitialIncludedTotal);
        Assert.True(offer.TermsCurrent);
        Assert.True(quote.Context.CanConsent);
        Assert.False(quote.Context.ConsentCurrent);
        Assert.Equal(new[] { "user", "restaurant", "table" }, f.LockOrder);
        await Assert.ThrowsAsync<BadRequestException>(() => f.Service.AcceptAsync(100, new(Guid.NewGuid(), offer.Id, offer.Revision, false), default));
        var receipt = await Accept(f, offer);
        Assert.True(receipt.Context.ConsentCurrent);
        Assert.False(receipt.Context.CanConsent);
        Assert.Equal(offer.Total, receipt.Consent.Total);
        Assert.Equal(2, receipt.Consent.Items.Count);
        var read = await Read(f);
        Assert.True(read.ConsentCurrent);
        Assert.Equal(receipt.Consent.Id, read.Consent!.Id);
        Assert.False(read.CanConvertToOrder);
        Assert.False(ReservationPreselectionPolicy.Ready);
        Assert.Equal(2, await f.Db.ReservationSelectionRevisions.CountAsync());
        Assert.Empty(await f.Db.Orders.ToListAsync());
        Assert.Empty(await f.Db.Payments.ToListAsync());
        Assert.Empty(await f.Db.InventoryMovements.ToListAsync());
    }

    [Theory]
    [InlineData("price")]
    [InlineData("unavailable")]
    [InlineData("removed")]
    [InlineData("category")]
    [InlineData("name")]
    [InlineData("selection")]
    public async Task AChangedTermCannotBeAcceptedAndDoesNotOverwriteTheOldOffer(string change)
    {
        await using var f = new ReservationProductOfferFixture();
        var old = (await Quote(f)).Context.Offer!;
        switch (change)
        {
            case "price": (await f.Db.Items.SingleAsync(row => row.Id == 10)).BasePrice++; break;
            case "unavailable": (await f.Db.Items.SingleAsync(row => row.Id == 10)).IsAvailable = false; break;
            case "removed": (await f.Db.Items.SingleAsync(row => row.Id == 10)).IsDeleted = true; break;
            case "category": (await f.Db.Categories.SingleAsync()).IsActive = false; break;
            case "name": (await f.Db.Items.SingleAsync(row => row.Id == 10)).Name = "New Latte"; break;
            case "selection":
                f.Db.ReservationSelectionRevisions.Add(new ReservationSelectionRevision { ReservationId = 100, Revision = 3, RequestId = Guid.NewGuid(),
                    RequestHash = "out-of-band test", ActorUserId = 1, ChangedAt = DateTime.UtcNow,
                    Lines = [new ReservationSelectionLine { ItemId = 10, Name = "Latte", InitialUnitPrice = 12, Quantity = 1 }] }); break;
        }
        await f.Db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Accept(f, old));
        Assert.Equal(ErrorCode.ProductOfferChanged, error.Code);
        var read = await Read(f);
        Assert.False(read.Offer!.TermsCurrent);
        Assert.False(read.CanConsent);
        Assert.Equal(old.Total, read.Offer.Total);
        Assert.Empty(await f.Db.ReservationProductConsents.ToListAsync());
        var next = await Quote(f, 1, read.SelectionRevision);
        Assert.Equal(2, next.Context.Offer!.Revision);
        Assert.True(next.Context.Offer.TermsCurrent);
    }

    [Fact]
    public async Task PriceReturningToItsOldValueCannotResurrectConsentAndHistoryStaysImmutable()
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        var consent = (await Accept(f, offer)).Consent;
        var product = await f.Db.Items.SingleAsync(row => row.Id == 10);
        product.BasePrice++;
        await f.Db.SaveChangesAsync();
        Assert.False((await Read(f)).ConsentCurrent);
        product.BasePrice--;
        await f.Db.SaveChangesAsync();
        Assert.False((await Read(f)).ConsentCurrent);
        var history = await f.Service.HistoryAsync(100, null, ReservationOfferAudience.Customer, 1, 20, default);
        Assert.False(Assert.Single(history.Items).IsCurrent);
        Assert.Equal(consent.Total, history.Items[0].Consent.Total);
        Assert.Equal(consent.Items, history.Items[0].Consent.Items);
    }

    [Fact]
    public async Task SubsetChangesOnlyTheOfferAndNeverChangesAOrReusesOldConsent()
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        var next = await Quote(f, 1, 2, [10]);
        Assert.False(next.Context.ConsentCurrent);
        Assert.True(next.Context.CanConsent);
        Assert.Equal(8, next.Context.Offer!.Total);
        Assert.True(Assert.Single(next.Context.Offer.Items, row => row.ItemId == 10).ExcludedByCustomer);
        Assert.Equal(2, await f.Db.ReservationSelectionRevisions.CountAsync());
        Assert.Equal(2, (await f.Db.ReservationSelectionRevisions.Include(row => row.Lines).SingleAsync(row => row.Revision == 2)).Lines.Count);
        await Assert.ThrowsAsync<BadRequestException>(() => Quote(f, 2, 2, []));
        await Assert.ThrowsAsync<BadRequestException>(() => Quote(f, 2, 2, [10, 999]));
        var empty = await Quote(f, 2, 2, [10, 11]);
        Assert.False(empty.Context.CanConsent);
        Assert.Equal(0, empty.Context.Offer!.Total);
        Assert.All(empty.Context.Offer.Items, row => Assert.Null(row.LineAmount));
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Accept(f, empty.Context.Offer));
        Assert.Equal(ErrorCode.ProductOfferEmpty, error.Code);
        Assert.Equal(StatusIds.Reservation(ReservationStatus.Confirmed), (await f.Db.Reservations.SingleAsync()).StatusId);
        Assert.Equal(5, (await f.Db.Reservations.SingleAsync()).DepositAmount);
    }

    [Theory]
    [InlineData("stock", "unavailable")]
    [InlineData("inactive", "notOnSale")]
    [InlineData("deleted", "notOnSale")]
    [InlineData("category", "notOnSale")]
    public async Task MissingOrUnavailableLinesRemainVisibleButAreNotConsented(string change, string expected)
    {
        await using var f = new ReservationProductOfferFixture();
        var item = await f.Db.Items.SingleAsync(row => row.Id == 10);
        switch (change)
        {
            case "stock": item.IsAvailable = false; break;
            case "inactive": item.IsActive = false; break;
            case "deleted": item.IsDeleted = true; break;
            case "category": (await f.Db.Categories.SingleAsync()).IsActive = false; break;
        }
        await f.Db.SaveChangesAsync();
        var offer = (await Quote(f)).Context.Offer!;
        var excluded = Assert.Single(offer.Items, row => row.ItemId == 10);
        Assert.Equal(expected, excluded.Availability);
        Assert.False(excluded.Included);
        Assert.Null(excluded.LineAmount);
        Assert.Equal("Latte", excluded.Name);
        if (change != "category")
        {
            var consent = await Accept(f, offer);
            Assert.Equal(11, Assert.Single(consent.Consent.Items).ItemId);
            Assert.Equal(8, consent.Consent.Total);
        }
        else Assert.False((await Read(f)).CanConsent);
    }

    [Fact]
    public async Task QuoteAndConsentReplayHaveSameKeysButReportCurrentValiditySeparately()
    {
        await using var f = new ReservationProductOfferFixture();
        var quoteBody = new CreateReservationProductQuoteRequest(Guid.NewGuid(), 2, 0, []);
        var first = await f.Service.QuoteAsync(100, quoteBody, default);
        Assert.Equal(first.AppliedOfferId, (await f.Service.QuoteAsync(100, quoteBody, default)).AppliedOfferId);
        await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.QuoteAsync(100, quoteBody with { ExcludedItemIds = [10] }, default));
        var acceptBody = new AcceptReservationProductOfferRequest(Guid.NewGuid(), first.AppliedOfferId, 1, true);
        var accepted = await f.Service.AcceptAsync(100, acceptBody, default);
        var next = await Quote(f, 1);
        var replay = await f.Service.AcceptAsync(100, acceptBody, default);
        Assert.Equal(accepted.Consent.Id, replay.Consent.Id);
        Assert.False(replay.Context.ConsentCurrent);
        Assert.Equal(2, replay.Context.Offer!.Revision);
        Assert.Equal(1, replay.Consent.OfferRevision);
        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.AcceptAsync(100,
            acceptBody with { OfferId = next.AppliedOfferId, ExpectedOfferRevision = 2 }, default));
        Assert.Equal(ErrorCode.ProductOfferRequestConflict, conflict.Code);
        Assert.Equal(1, await f.Db.ReservationProductConsents.CountAsync());
        Assert.Equal(first.AppliedOfferId, (await f.Service.QuoteRequestAsync(100, quoteBody.RequestId, default)).AppliedOfferId);
        Assert.Equal(accepted.Consent.Id, (await f.Service.ConsentRequestAsync(100, acceptBody.RequestId, default)).Consent.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ConsentRequestAsync(100, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task AnotherRequestForAnAlreadyConsentedOfferCannotCreateAnotherConsent()
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Accept(f, offer));
        Assert.Equal(ErrorCode.ProductOfferAlreadyConsented, error.Code);
        Assert.Equal(1, await f.Db.ReservationProductConsents.CountAsync());
    }

    [Theory]
    [InlineData("arrival")]
    [InlineData("cancel")]
    [InlineData("noShow")]
    [InlineData("completed")]
    [InlineData("contract")]
    [InlineData("table")]
    [InlineData("session")]
    [InlineData("role")]
    [InlineData("interval")]
    public async Task FreshLifecycleAndAccountAreCheckedAfterWaitingForTheLock(string change)
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        f.AtTableLock = async () =>
        {
            var row = await f.Db.Reservations.SingleAsync();
            switch (change)
            {
                case "arrival": row.ArrivedAt = null; break;
                case "cancel": row.StatusId = StatusIds.Reservation(ReservationStatus.Cancelled); break;
                case "noShow": row.StatusId = StatusIds.Reservation(ReservationStatus.NoShow); break;
                case "completed": row.CompletedAt = DateTime.UtcNow; break;
                case "contract": (await f.Db.RestaurantContracts.SingleAsync()).EndDate = DateTime.UtcNow.AddDays(-1); break;
                case "table": (await f.Db.Tables.SingleAsync()).IsActive = false; break;
                case "session": (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 1)).RevokedAt = DateTime.UtcNow; break;
                case "role": f.Http.Request.Headers[ECafe.Shared.Http.RequestHeaderNames.ActiveRoleId] = "4"; break;
                case "interval": f.ServiceIntervalOpen = false; break;
            }
            await f.Db.SaveChangesAsync();
        };
        await Assert.ThrowsAnyAsync<BaseException>(() => Accept(f, offer));
        Assert.Empty(await f.Db.ReservationProductConsents.ToListAsync());
    }

    [Fact]
    public async Task CustomerOwnershipAndRestaurantReadOnlyAreEnforcedIndependentlyOfA()
    {
        await using var f = new ReservationProductOfferFixture();
        await Quote(f);
        f.SignIn(3, 5);
        await Assert.ThrowsAsync<NotFoundException>(() => Read(f));
        await Assert.ThrowsAsync<NotFoundException>(() => Quote(f, 1));
        f.SignIn(2, 3);
        var manager = await f.Service.GetAsync(100, 1, ReservationOfferAudience.Restaurant, default);
        Assert.NotNull(manager.Offer);
        Assert.False(manager.CanRequestQuote);
        Assert.False(manager.CanConsent);
        await Assert.ThrowsAsync<ForbiddenException>(() => Quote(f, 1));
        f.Http.Request.Headers[ECafe.Shared.Http.RequestHeaderNames.ActiveRestaurantId] = "2";
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(100, 1, ReservationOfferAudience.Restaurant, default));
    }

    [Fact]
    public async Task OfferAndConsentHistoryCannotBeModifiedAndMalformedJsonIsRejected()
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        var page = await f.Service.HistoryAsync(100, null, ReservationOfferAudience.Customer, 1, 20, default);
        Assert.True(Assert.Single(page.Items).IsCurrent);
        (await f.Db.ReservationProductConsents.SingleAsync()).ActorUserId = 3;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AcceptReservationProductOfferRequest>("{\"Accepted\":true}"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AcceptReservationProductOfferRequest>("{\"RequestId\":\"00000000-0000-0000-0000-000000000001\",\"OfferId\":1,\"ExpectedOfferRevision\":1,\"Accepted\":true,\"Price\":1}"));
    }

    [Fact]
    public async Task AnAssignedWaiterMayOnlyReadBForTheirOwnOpenSessionAndCannotImpersonateTheCustomer()
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        f.Db.UserRestaurants.Add(new UserRestaurant { Id = 2, UserId = 3, RestaurantId = 1, RoleId = 4, IsActive = true });
        f.Db.RolePermissions.Add(new RolePermission { RoleId = 4, PermissionId = (int)PermissionCode.RecordReservationArrival });
        var reservation = await f.Db.Reservations.SingleAsync();
        reservation.StatusId = StatusIds.Reservation(ReservationStatus.Seated);
        reservation.SeatedAt = DateTime.UtcNow;
        f.Db.TableSessions.Add(new TableSession { Id = 1, RestaurantId = 1, ReservationId = 100, TableId = 1, CustomerUserId = 1,
            WaiterUserId = 3, OpenedAt = DateTime.UtcNow, StatusId = StatusIds.TableSession(TableSessionStatus.Open) });
        await f.Db.SaveChangesAsync();
        f.SignIn(3, 5);
        f.Http.Request.Headers[ECafe.Shared.Http.RequestHeaderNames.ActiveRoleId] = "4";
        var waiter = await f.Service.GetAsync(100, 1, ReservationOfferAudience.AssignedWaiter, default);
        Assert.NotNull(waiter.Offer);
        Assert.False(waiter.CanConsent);
        Assert.False(waiter.CanRequestQuote);
        await Assert.ThrowsAsync<ForbiddenException>(() => Accept(f, offer));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(100, 1, ReservationOfferAudience.Restaurant, default));
        (await f.Db.TableSessions.SingleAsync()).WaiterUserId = 2;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(100, 1, ReservationOfferAudience.AssignedWaiter, default));
    }

    [Fact]
    public async Task ClosedSeatedSessionAndExpiredServiceBoundaryOnlyLeaveHistoricalConsent()
    {
        await using var f = new ReservationProductOfferFixture();
        var offer = (await Quote(f)).Context.Offer!;
        await Accept(f, offer);
        var reservation = await f.Db.Reservations.SingleAsync();
        reservation.StatusId = StatusIds.Reservation(ReservationStatus.Seated);
        reservation.SeatedAt = DateTime.UtcNow;
        f.Db.TableSessions.Add(new TableSession { Id = 1, RestaurantId = 1, ReservationId = 100, TableId = 1, CustomerUserId = 1,
            WaiterUserId = 2, OpenedAt = DateTime.UtcNow, StatusId = StatusIds.TableSession(TableSessionStatus.Open) });
        await f.Db.SaveChangesAsync();
        Assert.True((await Read(f)).ConsentCurrent);
        (await f.Db.TableSessions.SingleAsync()).ClosedAt = DateTime.UtcNow;
        await f.Db.SaveChangesAsync();
        var read = await Read(f);
        Assert.False(read.Available);
        Assert.False(read.ConsentCurrent);
        Assert.NotNull(read.Consent);
        var history = await f.Service.HistoryAsync(100, null, ReservationOfferAudience.Customer, 1, 20, default);
        Assert.False(Assert.Single(history.Items).IsCurrent);
    }

    [Fact]
    public async Task StaleQuoteBaselineAndInvalidExclusionsCannotAppendAnyNewState()
    {
        await using var f = new ReservationProductOfferFixture();
        await Quote(f);
        var stale = await Assert.ThrowsAsync<BusinessRuleException>(() => Quote(f));
        Assert.Equal(ErrorCode.ProductOfferChanged, stale.Code);
        await Assert.ThrowsAsync<BadRequestException>(() => Quote(f, 1, 2, [10, 10]));
        await Assert.ThrowsAsync<BadRequestException>(() => Quote(f, 1, 2, [-1]));
        Assert.Equal(1, await f.Db.ReservationProductOffers.CountAsync());
        Assert.Empty(await f.Db.ReservationProductConsents.ToListAsync());
    }

    /// <summary>Customer GET helper-i hec bir implicit quote ve consent yaratmir.</summary>
    private static Task<ReservationProductOfferContext> Read(ReservationProductOfferFixture f)
        => f.Service.GetAsync(100, null, ReservationOfferAudience.Customer, default);

    /// <summary>Her yeni quote niyyetine UUID verir; replay testleri original body-ni saxlayir.</summary>
    private static Task<ReservationProductQuoteReceipt> Quote(ReservationProductOfferFixture f, long offerRevision = 0, long selectionRevision = 2, int[]? excluded = null)
        => f.Service.QuoteAsync(100, new(Guid.NewGuid(), selectionRevision, offerRevision, excluded ?? []), default);

    /// <summary>Yalniz gorulen exact quote ucun aciq musteri tesdiqi yaradir.</summary>
    private static Task<ReservationProductConsentReceipt> Accept(ReservationProductOfferFixture f, ReservationProductOfferResponse offer)
        => f.Service.AcceptAsync(100, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
}
