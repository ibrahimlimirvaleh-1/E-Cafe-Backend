using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task PreselectionDPackageWithoutOrdersBlocksNewSelectionButKeepsOrdinaryReservation()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using var db = f.Context();
        await DSettings(db).SetAsync(1001, new(true, 1), default);
        await DReplacePackageAsync(db, PackageModule.None);

        var settings = await DSettings(db).GetAsync(1001, default);
        Assert.True(settings.Enabled);
        Assert.False(settings.CanCreateSelection);
        var publicSettings = await DSettings(db).GetPublicAsync(1001, default);
        Assert.False(publicSettings.Enabled);
        Assert.True(publicSettings.Ready);
        Assert.False(publicSettings.CanCreateSelection);
        Assert.True(publicSettings.ExistingSelectionSupported);
        Assert.Equal(nameof(ErrorCode.PackageModuleUnavailable), publicSettings.UnavailableReasonCode);

        var rejection = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            DReservations(db).CreateReservationAsync(1001, DCreateRequest()));
        Assert.Equal(409, rejection.StatusCode);
        Assert.Equal(ErrorCode.PackageModuleUnavailable, rejection.Code);
        Assert.Empty(await db.Reservations.ToListAsync());
        Assert.Empty(await db.ReservationSelectionRevisions.ToListAsync());

        var ordinary = DCreateRequest();
        ordinary.PreselectionItems = null;
        ordinary.PreselectionRequestId = null;
        var reservation = await DReservations(db).CreateReservationAsync(1001, ordinary);
        Assert.Null(reservation.PreselectionRequestId);
        Assert.Single(await db.Reservations.ToListAsync());
        Assert.Empty(await db.Orders.ToListAsync());
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDDowngradeKeepsSelectionAndConsentButDeniesNewConversion()
    {
        await using var f = await PreselectionDDatabaseAsync();
        var request = DCreateRequest();
        int id;
        await using (var customer = f.Context())
        {
            await DReplacePackageAsync(customer, PackageModule.Orders);
            await DSettings(customer).SetAsync(1001, new(true, 1), default);
            Assert.True((await DSettings(customer).GetPublicAsync(1001, default)).CanCreateSelection);
            id = (await DReservations(customer).CreateReservationAsync(1001, request)).Id;
            await DReplacePackageAsync(customer, PackageModule.None);
        }
        await using (var customer = f.Context())
        {
            Assert.Equal(id, (await DReservations(customer).CreateReservationAsync(1001, request)).Id);
            var service = SelectionService(customer);
            var read = await service.GetAsync(id, null, default);
            Assert.Equal("readOnly", read.Mode);
            Assert.Equal(nameof(ErrorCode.PackageModuleUnavailable), read.ReadOnlyReasonCode);
            Assert.Equal("less salt", Assert.Single(read.Items).Note);
            Assert.Equal(1, (await service.HistoryAsync(id, null, 1, 20, default)).TotalCount);
            Assert.Equal(ErrorCode.PackageModuleUnavailable, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                service.SaveAsync(id, new(Guid.NewGuid(), 1, [new(1001, 3)]), default))).Code);
            var manager = SelectionService(customer, DAccessor(1004));
            Assert.Single((await manager.GetAsync(id, 1001, default)).Items);
            await Assert.ThrowsAsync<ForbiddenException>(() => manager.GetAsync(id, 1002, default));
        }

        CreateReservationOrderConversionRequest conversion;
        await using (var customer = f.Context()) await DReplacePackageAsync(customer, PackageModule.Orders);
        await using (var staff = f.Context()) await DReservations(staff, 1003).MarkArrivalAsync(1001, id);
        await using (var staff = f.Context()) await DReservations(staff, 1003).CheckInReservationAsync(1001, id);
        await using (var customer = f.Context())
        {
            var offer = (await ProductOfferService(customer).QuoteAsync(id, new(Guid.NewGuid(), 1, 0, []), default)).Context.Offer!;
            var accepted = await ProductOfferService(customer).AcceptAsync(id, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
            conversion = new(Guid.NewGuid(), (await customer.TableSessions.SingleAsync()).Id, 1, offer.Id, offer.Revision, accepted.Consent.Id);
        }
        await using (var waiter = f.Context())
        {
            var service = ConversionService(waiter);
            Assert.True((await service.GetAsync(id, 1001, ReservationOfferAudience.AssignedWaiter, default)).CanConvert);
            await DReplacePackageAsync(waiter, PackageModule.None);

            var context = await service.GetAsync(id, 1001, ReservationOfferAudience.AssignedWaiter, default);
            Assert.False(context.CanConvert);
            Assert.Equal(nameof(ErrorCode.PackageModuleUnavailable), context.UnavailableReasonCode);
            Assert.Equal(conversion.ConsentId, context.CandidateConsent!.Id);
            var rejection = await Assert.ThrowsAsync<BusinessRuleException>(() => service.ConvertAsync(1001, id, conversion, default));
            Assert.Equal(409, rejection.StatusCode);
            Assert.Equal(ErrorCode.PackageModuleUnavailable, rejection.Code);
        }
        await using var final = f.Context();
        Assert.Single(await final.ReservationSelectionRevisions.ToListAsync());
        Assert.Single(await final.ReservationProductConsents.ToListAsync());
        Assert.Empty(await final.ReservationOrderConversions.ToListAsync());
        Assert.Empty(await final.Orders.ToListAsync());
        Assert.Empty(await final.OrderStockReservations.ToListAsync());
        Assert.Empty(await final.InventoryMovements.ToListAsync());
        Assert.Empty(await final.Payments.ToListAsync());
    }

    /// <summary>Sınaqda əvvəlki müqaviləni bağlayır və yeni hüquqları ayrıca aktiv müqaviləyə bağlayır.</summary>
    private static async Task DReplacePackageAsync(ECafe.Infrastructure.Context.ECafeDbContext db, PackageModule modules)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var active = await db.RestaurantContracts.SingleAsync(row => row.StatusId == StatusIds.Contract(ContractStatus.Active));
        active.StatusId = StatusIds.Contract(ContractStatus.Terminated);
        await db.SaveChangesAsync();
        var package = new RestaurantPackage { Name = "Preselection fixture", CurrentVersionNumber = 1, DraftModules = modules };
        var version = new RestaurantPackageVersion { Package = package, Version = 1, Modules = modules, PublishedAt = DateTime.UtcNow };
        db.RestaurantContracts.Add(new RestaurantContract
        {
            RestaurantId = active.RestaurantId, ContractNumber = $"D-package-{Guid.NewGuid():N}", PackageVersion = version,
            PaymentPolicyId = active.PaymentPolicyId, StartDate = DateTime.UtcNow, StatusId = StatusIds.Contract(ContractStatus.Active)
        });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        db.ChangeTracker.Clear();
    }

    [StockPostgresFact]
    public async Task PreselectionDConsentReceiptTimestampMatchesItsCurrentContextAndRecoveredResult()
    {
        await using var f = await ProductOfferDatabaseAsync();
        var quote = await ProductQuoteAsync(f);
        var now = DateTimeOffset.UtcNow;
        var tick = now.UtcTicks / TimeSpan.TicksPerMicrosecond * TimeSpan.TicksPerMicrosecond + 7;
        var clock = new PreselectionConsentTestClock(new DateTimeOffset(tick, TimeSpan.Zero));
        var request = new ECafe.Application.DTOs.Reservation.ArrivalOffer.AcceptReservationProductOfferRequest(Guid.NewGuid(), quote.Id, quote.Revision, true);
        await using var db = f.Context();
        var receipt = await ProductOfferService(db, clock: clock).AcceptAsync(2001, request, default);
        Assert.Equal(receipt.Context.Consent!.AcceptedAt, receipt.Consent.AcceptedAt);
        await using var read = f.Context();
        var recovered = await ProductOfferService(read).ConsentRequestAsync(2001, request.RequestId, default);
        Assert.Equal(receipt.Consent.AcceptedAt, recovered.Consent.AcceptedAt);
        Assert.Equal(0, receipt.Consent.AcceptedAt.Ticks % TimeSpan.TicksPerMicrosecond);
    }

    [StockPostgresFact]
    public async Task PreselectionDInitialCreateThroughSettlementUsesOnlyRealBusinessServices()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context())
        {
            Assert.False((await DSettings(manager).GetAsync(1001, default)).Enabled);
            Assert.True((await DSettings(manager).SetAsync(1001, new(true, 1), default)).CanCreateSelection);
        }
        var request = DCreateRequest();
        int reservationId;
        await using (var customer = f.Context())
        {
            var result = await DReservations(customer).CreateReservationAsync(1001, request);
            reservationId = result.Id;
            Assert.Equal(request.PreselectionRequestId, result.PreselectionRequestId);
            Assert.Equal(1, result.PreselectionRevision);
        }
        await using (var customer = f.Context())
        {
            Assert.Equal(reservationId, (await DReservations(customer).CreateReservationAsync(1001, request)).Id);
            var selection = await SelectionService(customer).GetAsync(reservationId, null, default);
            Assert.Equal("edit", selection.Mode);
            Assert.Equal("less salt", Assert.Single(selection.Items).Note);
            Assert.Empty(await customer.Orders.ToListAsync());
            Assert.Empty(await customer.OrderStockReservations.ToListAsync());
            Assert.Empty(await customer.Payments.ToListAsync());
        }
        await using (var staff = f.Context()) await DReservations(staff, 1003).MarkArrivalAsync(1001, reservationId);
        await using (var staff = f.Context()) await DReservations(staff, 1003).CheckInReservationAsync(1001, reservationId);
        int sessionId;
        CreateReservationOrderConversionRequest conversion;
        await using (var customer = f.Context())
        {
            sessionId = (await customer.TableSessions.SingleAsync()).Id;
            var offer = (await ProductOfferService(customer).QuoteAsync(reservationId, new(Guid.NewGuid(), 1, 0, []), default)).Context.Offer!;
            var accepted = await ProductOfferService(customer).AcceptAsync(reservationId, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
            conversion = new(Guid.NewGuid(), sessionId, 1, offer.Id, offer.Revision, accepted.Consent.Id);
        }
        int orderId;
        await using (var waiter = f.Context())
        {
            var result = await ConversionService(waiter).ConvertAsync(1001, reservationId, conversion, default);
            orderId = result.Context.Conversion!.Order.Id;
            Assert.Equal(6m, result.Context.Conversion.Accepted.Total);
            Assert.Empty(await waiter.OrderStockReservations.ToListAsync());
            Assert.Empty(await waiter.InventoryMovements.ToListAsync());
        }
        await using (var waiter = f.Context())
        {
            await DReplacePackageAsync(waiter, PackageModule.None);
            var service = ConversionService(waiter);
            var replay = await service.ConvertAsync(1001, reservationId, conversion, default);
            Assert.True(replay.IsReplay);
            Assert.Equal(orderId, replay.Context.Conversion!.Order.Id);
            Assert.Equal(orderId, (await service.GetRequestAsync(1001, reservationId, conversion.RequestId, default)).Context.Conversion!.Order.Id);
        }
        await using (var waiter = f.Context()) await ConversionKitchen(waiter).SendAsync(1001, sessionId, orderId);
        await using (var kitchen = f.Context()) await Service(kitchen).AcceptAsync(1001, orderId);
        await using (var kitchen = f.Context()) await Service(kitchen).StartPreparingAsync(1001, orderId);
        await using (var kitchen = f.Context()) await Service(kitchen).MarkReadyAsync(1001, orderId);
        await using (var waiter = f.Context()) await DOrders(waiter).MarkServedAsync(1001, sessionId, orderId);
        await using (var unpaid = f.Context())
            Assert.Equal(ErrorCode.SessionBillUnpaid, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                DReservations(unpaid, 1003).CompleteOwnReservationAsync(1001, reservationId))).Code);
        int paymentId;
        await using (var customer = f.Context()) paymentId = (await DBilling(customer).CheckoutAsync(sessionId, Guid.NewGuid().ToString("D"), default)).Id;
        await using (var customer = f.Context()) await DBilling(customer).SimulateAsync(sessionId, paymentId, ProviderOperationStatus.Succeeded, default);
        await using (var waiter = f.Context()) await DReservations(waiter, 1003).CompleteOwnReservationAsync(1001, reservationId);
        await using var read = f.Context();
        Assert.Single(await read.Reservations.ToListAsync());
        Assert.Single(await read.ReservationSelectionRevisions.ToListAsync());
        Assert.Single(await read.ReservationProductConsents.ToListAsync());
        Assert.Single(await read.ReservationOrderConversions.ToListAsync());
        Assert.Single(await read.Orders.ToListAsync());
        Assert.NotNull((await read.TableSessions.SingleAsync()).ClosedAt);
        Assert.Equal(9.5m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Equal(0m, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        Assert.Single(await read.InventoryMovements.ToListAsync());
        var payment = Assert.Single(await read.Payments.ToListAsync());
        Assert.True(payment.IsTest); Assert.Equal(6m, payment.Amount);
        Assert.Equal(1, (await SelectionService(read).HistoryAsync(reservationId, null, 1, 20, default)).TotalCount);
    }

    [StockPostgresFact]
    public async Task PreselectionDInitialCreationReplayAndDifferentBodyCannotDuplicateReservation()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        var request = DCreateRequest();
        await using var first = f.Context();
        await using var second = f.Context();
        var results = await Task.WhenAll(DReservations(first).CreateReservationAsync(1001, request), DReservations(second).CreateReservationAsync(1001, request));
        Assert.Equal(results[0].Id, results[1].Id);
        request.PreselectionItems = [new(1001, 3)];
        await using var changed = f.Context();
        Assert.Equal(ErrorCode.PreselectionRequestConflict, (await Assert.ThrowsAsync<BusinessRuleException>(() => DReservations(changed).CreateReservationAsync(1001, request))).Code);
        Assert.Single(await changed.Reservations.ToListAsync());
        Assert.Single(await changed.ReservationSelectionRevisions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDFailureAfterDatabaseSaveRollsBackReservationAndInitialSelection()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        var notices = new Mock<INotificationService>();
        notices.Setup(row => row.CreateAsync(It.IsAny<ECafe.Application.DTOs.Notification.CreateNotificationRequest>())).ThrowsAsync(new InvalidOperationException("D synthetic notification failure"));
        await using (var customer = f.Context()) await Assert.ThrowsAsync<InvalidOperationException>(() => DReservations(customer, notifications: notices.Object).CreateReservationAsync(1001, DCreateRequest()));
        await using var read = f.Context();
        Assert.Empty(await read.Reservations.ToListAsync());
        Assert.Empty(await read.ReservationSelectionRevisions.ToListAsync());
        Assert.Empty(await read.ReservationSelectionLines.ToListAsync());
        Assert.Empty(await read.Orders.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDClosedSettingRejectsStaleNewSelectionButPreservesReductionAndHistory()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        int id;
        await using (var customer = f.Context()) id = (await DReservations(customer).CreateReservationAsync(1001, DCreateRequest())).Id;
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(false, 2), default);
        await using (var customer = f.Context())
        {
            Assert.Equal(ErrorCode.PreselectionDisabled, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                DReservations(customer).CreateReservationAsync(1001, DCreateRequest()))).Code);
            Assert.Equal("reduceOnly", (await SelectionService(customer).GetAsync(id, null, default)).Mode);
            await SelectionService(customer).SaveAsync(id, new(Guid.NewGuid(), 1, [new(1001, 1, "less salt")]), default);
            Assert.Equal(ErrorCode.PreselectionDisabled, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                SelectionService(customer).SaveAsync(id, new(Guid.NewGuid(), 2, [new(1001, 2, "less salt")]), default))).Code);
            Assert.Equal(2, (await SelectionService(customer).HistoryAsync(id, null, 1, 20, default)).TotalCount);
        }
    }

    [StockPostgresFact]
    public async Task PreselectionDCreationRechecksSettingAfterWaitingAndLeavesNoOrphans()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        await using var blocker = f.Context();
        await using var tx = await blocker.Database.BeginTransactionAsync();
        await new RestaurantRepository(blocker).AcquireScheduleLockAsync(1001);
        await using var writer = f.Context();
        var pending = DReservations(writer).CreateReservationAsync(1001, DCreateRequest());
        (await blocker.Restaurants.SingleAsync()).ReservationPreselectionEnabled = false;
        await blocker.SaveChangesAsync();
        await tx.CommitAsync();
        Assert.Equal(ErrorCode.PreselectionDisabled, (await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(20)))).Code);
        await using var read = f.Context();
        Assert.Empty(await read.Reservations.ToListAsync());
        Assert.Empty(await read.ReservationSelectionRevisions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDCreationRechecksRevokedCustomerWhileWaitingForAccountLock()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        await using var blocker = f.Context();
        await using var tx = await blocker.Database.BeginTransactionAsync();
        await new UserRefreshTokenRepository(blocker).AcquireUserLockAsync(1001);
        await using var writer = f.Context();
        await writer.Database.OpenConnectionAsync();
        var pid = ((Npgsql.NpgsqlConnection)writer.Database.GetDbConnection()).ProcessID;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var pending = DReservations(writer).CreateReservationAsync(1001, DCreateRequest(), timeout.Token);
        try
        {
            await WaitForSelectionCustomerLockAsync(blocker, pid, timeout.Token);
            await new RestaurantRepository(blocker).AcquireScheduleLockAsync(1001, timeout.Token);
            (await blocker.UserRefreshTokens.SingleAsync(row => row.UserId == 1001)).RevokedAt = DateTime.UtcNow;
            await blocker.SaveChangesAsync();
            await tx.CommitAsync();
            await Assert.ThrowsAsync<ForbiddenException>(() => pending);
        }
        finally
        {
            timeout.Cancel();
            await tx.DisposeAsync();
            try { await pending; } catch (Exception) when (timeout.IsCancellationRequested) { }
        }
        await using var read = f.Context();
        Assert.Empty(await read.Reservations.ToListAsync());
        Assert.Empty(await read.ReservationSelectionRevisions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDOrdinaryCreationWaitsForAccountBeforeRestaurantSchedule()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using var product = f.Context();
        await using var transaction = await product.Database.BeginTransactionAsync();
        // Məhsullu yaradılışın hesab kilidi adi sorğunun restoran kilidini qabaqcadan tutmasına imkan verməməlidir.
        await SelectionService(product).LockCreationAsync(DCreateRequest(), default);
        await using var ordinary = f.Context();
        await ordinary.Database.OpenConnectionAsync();
        var pid = ((Npgsql.NpgsqlConnection)ordinary.Database.GetDbConnection()).ProcessID;
        var request = DCreateRequest();
        request.PreselectionRequestId = null;
        request.PreselectionItems = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var pending = DReservations(ordinary).CreateReservationAsync(1001, request, timeout.Token);
        try
        {
            await WaitForSelectionCustomerLockAsync(product, pid, timeout.Token);
            await new RestaurantRepository(product).AcquireScheduleLockAsync(1001, timeout.Token);
            await transaction.CommitAsync(timeout.Token);
            Assert.Null((await pending).PreselectionRequestId);
        }
        finally
        {
            timeout.Cancel();
            await transaction.DisposeAsync();
            try { await pending; } catch (Exception) when (timeout.IsCancellationRequested) { }
        }
        await using var read = f.Context();
        Assert.Single(await read.Reservations.ToListAsync());
        Assert.Empty(await read.ReservationSelectionRevisions.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDUnavailableInitialItemRejectsTheEntireReservation()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        await using (var edit = f.Context())
        {
            (await edit.Items.SingleAsync()).IsAvailable = false;
            await edit.SaveChangesAsync();
        }
        await using (var customer = f.Context())
            Assert.Equal(ErrorCode.PreselectionItemUnavailable, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
                DReservations(customer).CreateReservationAsync(1001, DCreateRequest()))).Code);
        await using var read = f.Context();
        Assert.Empty(await read.Reservations.ToListAsync());
        Assert.Empty(await read.ReservationSelectionLines.ToListAsync());
        Assert.Empty(await read.Orders.ToListAsync());
    }

    [StockPostgresFact]
    public async Task PreselectionDEnabledCustomerEditKeepsInitialSnapshotAndAppendingHistoryDoesNotReserveStock()
    {
        await using var f = await PreselectionDDatabaseAsync();
        await using (var manager = f.Context()) await DSettings(manager).SetAsync(1001, new(true, 1), default);
        int id;
        await using (var customer = f.Context()) id = (await DReservations(customer).CreateReservationAsync(1001, DCreateRequest())).Id;
        await using (var catalog = f.Context())
        {
            var product = await catalog.Items.SingleAsync();
            product.BasePrice = 4; product.Name = "Updated meal";
            await catalog.SaveChangesAsync();
        }
        await using var write = f.Context();
        var result = await SelectionService(write).SaveAsync(id, new(Guid.NewGuid(), 1, [new(1001, 3, "new note")]), default);
        Assert.Equal(2, result.AppliedRevision);
        var line = Assert.Single(result.Selection.Items);
        Assert.Equal("Meal", line.Name); Assert.Equal(3, line.InitialUnitPrice); Assert.Equal(3, line.Quantity);
        Assert.Equal("new note", line.Note);
        Assert.Equal(2, await write.ReservationSelectionRevisions.CountAsync());
        Assert.Empty(await write.OrderStockReservations.ToListAsync());
        Assert.Empty(await write.InventoryMovements.ToListAsync());
        Assert.Empty(await write.Payments.ToListAsync());
    }

    /// <summary>Gelecek yaxin vaxt secir; real saat/geliş penceresini ve yeni cutoff yaratmamaq sertini saxlayir.</summary>
    private static CreateReservationRequest DCreateRequest() => new() { TableId = 1001, PeopleCount = 2, ReservedAt = DateTimeOffset.UtcNow.AddMinutes(2),
        ExpectedDepositAmount = 0, PreselectionRequestId = Guid.NewGuid(), PreselectionItems = [new(1001, 2, "less salt")] };

}
