using System.Security.Claims;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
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
    public async Task SelectionPostgresWaitingForCustomerDoesNotHoldRestaurantLock()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var block = f.Context();
        await using var transaction = await block.Database.BeginTransactionAsync();
        await new UserRefreshTokenRepository(block).AcquireUserLockAsync(1001);
        await using var write = f.Context();
        await write.Database.OpenConnectionAsync();
        var processId = ((Npgsql.NpgsqlConnection)write.Database.GetDbConnection()).ProcessID;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var pending = SelectionService(write).SaveAsync(2001, new(Guid.NewGuid(), 1, []), timeout.Token);
        try
        {
            await WaitForSelectionCustomerLockAsync(block, processId, timeout.Token);
            // Müştəri kilidini tutan axın restoran kilidini də ala bilməlidir; əks sıra deadlock yaradır.
            await new RestaurantRepository(block).AcquireScheduleLockAsync(1001, timeout.Token);
            await transaction.CommitAsync(timeout.Token);
            Assert.Equal(2, (await pending).AppliedRevision);
        }
        finally
        {
            timeout.Cancel();
            await transaction.DisposeAsync();
            // Uğursuz sınaqda da pending sorğunu tamamlayıb yalnız öz bazasının bağlantılarını buraxır.
            try { await pending; } catch (Exception) when (timeout.IsCancellationRequested) { }
        }
        await using var read = f.Context();
        Assert.Equal(2, await read.ReservationSelectionRevisions.CountAsync());
    }

    /// <summary>Süni gecikmə yerinə real PG sessiyasının istifadəçi sətirinin kilidini gözlədiyini yoxlayır; timeout yalnız sınağa aiddir.</summary>
    private static async Task WaitForSelectionCustomerLockAsync(ECafeDbContext context, int processId, CancellationToken token)
    {
        while (!await context.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM pg_locks WHERE pid = {processId} AND locktype IN ('transactionid', 'tuple') AND NOT granted").AnyAsync(token))
            await Task.Delay(20, token);
    }

    [StockPostgresFact]
    public async Task SelectionPostgresSameRevisionParallelWritesHaveExactlyOneWinner()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var a = f.Context();
        await using var b = f.Context();
        var attempts = await Task.WhenAll(AttemptSelectionAsync(SelectionService(a), new(Guid.NewGuid(), 1, [new(1001, 1, "note")])),
            AttemptSelectionAsync(SelectionService(b), new(Guid.NewGuid(), 1, []))).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(attempts, row => row is null);
        Assert.Equal(ErrorCode.PreselectionRevisionConflict, Assert.Single(attempts.OfType<BaseException>()).Code);
        await using var read = f.Context();
        Assert.Equal(2, await read.ReservationSelectionRevisions.CountAsync());
        Assert.Equal(2, await read.Orders.CountAsync());
        Assert.Equal(1m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await read.Payments.ToListAsync());
        Assert.Empty(await read.InventoryMovements.ToListAsync());
    }

    [StockPostgresFact]
    public async Task SelectionPostgresSameRequestParallelReplayDoesNotDuplicateHistory()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var a = f.Context();
        await using var b = f.Context();
        var request = new SaveReservationSelectionRequest(Guid.NewGuid(), 1, [new(1001, 1, "note")]);
        var results = await Task.WhenAll(SelectionService(a).SaveAsync(2001, request, default),
            SelectionService(b).SaveAsync(2001, request, default)).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.All(results, row => Assert.Equal(2, row.AppliedRevision));
        await using var read = f.Context();
        Assert.Equal(2, await read.ReservationSelectionRevisions.CountAsync());
        var response = await SelectionService(read).GetAsync(2001, null, default);
        Assert.Equal(1, Assert.Single(response.Items).Quantity);
        Assert.Equal(3m, response.CalculableTotal);
    }

    [StockPostgresFact]
    public async Task SelectionPostgresArrivalAfterLockWaitIsReadOnlyAndDoesNotAppend()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var block = f.Context();
        await using var tx = await block.Database.BeginTransactionAsync();
        await new TableRepository(block).AcquireReservationLockAsync(1001, 1001);
        await using var write = f.Context();
        var pending = SelectionService(write).SaveAsync(2001, new(Guid.NewGuid(), 1, []), default);
        var reservation = await block.Reservations.SingleAsync();
        reservation.ArrivedAt = DateTime.UtcNow;
        await block.SaveChangesAsync();
        await tx.CommitAsync();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(ErrorCode.PreselectionReadOnly, error.Code);
        await using var read = f.Context();
        Assert.Equal(1, await read.ReservationSelectionRevisions.CountAsync());
    }

    [StockPostgresFact]
    public async Task SelectionPostgresCreationGraphAndHistoryRollbackTogetherWithoutOrphans()
    {
        await using var f = await SelectionDatabaseAsync();
        await using (var write = f.Context())
        {
            await using var tx = await write.Database.BeginTransactionAsync();
            write.Reservations.Add(new Reservation { Id = 2002, CustomerUserId = 1001, RestaurantId = 1001, TableId = 1002,
                StatusId = StatusIds.Reservation(ReservationStatus.Confirmed), ReservedAt = DateTime.UtcNow.AddHours(1), NoShowDeadlineAt = DateTime.UtcNow.AddHours(2),
                SelectionRevisions = [new ReservationSelectionRevision { Revision = 1, RequestId = Guid.NewGuid(), RequestHash = "initial",
                    ChangedAt = DateTime.UtcNow, ActorUserId = 1001, Lines = [new ReservationSelectionLine { ItemId = 1001,
                        Quantity = 2, InitialUnitPrice = 3, Name = "Meal", Note = "note" }] }] });
            await write.SaveChangesAsync();
            Assert.Equal(2, await write.ReservationSelectionRevisions.CountAsync());
            await tx.RollbackAsync();
        }
        await using var read = f.Context();
        Assert.Equal(1, await read.Reservations.CountAsync());
        Assert.Equal(1, await read.ReservationSelectionRevisions.CountAsync());
        Assert.Equal(1, await read.ReservationSelectionLines.CountAsync());
    }

    [StockPostgresFact]
    public async Task SelectionPostgresMigrationOnlyAddsItsTablesAndNullableCreationMetadata()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var db = f.Context();
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(new ECafe.Infrastructure.Migrations.ReservationOrderConversions().DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        // B, A snapshot-una istinad edir; test bazasinda evvel sonrakı miqrasiyani geri qaytarir.
        foreach (var command in generator.Generate(new ECafe.Infrastructure.Migrations.ReservationProductOffers().DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM ops.reservation_selection_lines; DELETE FROM ops.reservation_selection_revisions;");
        var migration = new ECafe.Infrastructure.Migrations.ReservationSelectionStorage();
        foreach (var command in generator.Generate(migration.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.Null((await db.Reservations.AsNoTracking().SingleAsync()).PreselectionRequestId);
        Assert.Empty(await db.ReservationSelectionRevisions.ToListAsync());
        Assert.Equal(2, await db.Orders.CountAsync());
        Assert.Equal(1m, (await db.InventoryItems.SingleAsync()).QuantityOnHand);
    }

    [StockPostgresFact]
    public async Task SelectionPostgresMissingRequestIsNotSuccessAndCreationKeyIsCustomerScoped()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var db = f.Context();
        var error = await Assert.ThrowsAsync<NotFoundException>(() => SelectionService(db).GetRequestAsync(2001, Guid.NewGuid(), default));
        Assert.Equal(ErrorCode.PreselectionRequestNotFound, error.Code);
        var requestId = (await db.Reservations.SingleAsync()).PreselectionRequestId!.Value;
        var creation = await SelectionService(db).GetCreationAsync(1001, requestId, default);
        Assert.Equal(2001, creation.ReservationId);
        Assert.Equal(1, creation.Revision);
        await Assert.ThrowsAsync<NotFoundException>(() => SelectionService(db).GetCreationAsync(1002, requestId, default));
    }

    [StockPostgresFact]
    public async Task SelectionPostgresCreationReplayReloadsCurrentReservationFinancialAndSessionContext()
    {
        await using var f = await SelectionDatabaseAsync();
        await using var db = f.Context();
        var reservation = await db.Reservations.SingleAsync();
        var request = new CreateReservationRequest { TableId = 1001, PeopleCount = 2, ReservedAt = new(reservation.ReservedAt),
            PreselectionRequestId = reservation.PreselectionRequestId, ExpectedDepositAmount = 5,
            PreselectionItems = [new(1001, 2, "note")] };
        reservation.PreselectionRequestHash = ReservationSelectionRequestPolicy.CreationFingerprint(request);
        await db.SaveChangesAsync();
        var replay = await SelectionService(db).FindCreationAsync(1001, request, default);
        Assert.Equal(2001, replay!.Id);
        Assert.NotNull(replay.CustomerUser);
        Assert.NotNull(replay.Restaurant);
        Assert.NotNull(replay.Table);
        Assert.NotNull(replay.Status);
        Assert.Equal(5, replay.DepositAmount);
        Assert.Single(replay.SelectionRevisions);
        Assert.Equal(2, await db.Orders.CountAsync());
        Assert.Empty(await db.Payments.ToListAsync());
    }

    /// <summary>Her test ucun GUID-li yalniz loopback bazada musteri ve ilkin immutable snapshot qurur.</summary>
    private static async Task<Database> SelectionDatabaseAsync()
    {
        var fixture = await Database.CreateAsync(1m);
        await using var db = fixture.Context();
        var customer = await db.Users.SingleAsync(row => row.Id == 1001);
        customer.RoleId = 5;
        customer.SessionVersion = 1;
        db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 1001, SessionId = "selection-device", TokenHash = "selection-test",
            ExpiresAt = DateTime.UtcNow.AddDays(1) });
        db.RestaurantContracts.Add(new RestaurantContract { RestaurantId = 1001, ContractNumber = "selection-test",
            PaymentPolicyId = 1, StartDate = DateTime.UtcNow.AddDays(-1), StatusId = StatusIds.Contract(ContractStatus.Active) });
        db.Reservations.Add(new Reservation { Id = 2001, RestaurantId = 1001, CustomerUserId = 1001, TableId = 1001,
            PeopleCount = 2, DepositAmount = 5, ReservedAt = DateTime.UtcNow.AddHours(1), NoShowDeadlineAt = DateTime.UtcNow.AddHours(2),
            StatusId = StatusIds.Reservation(ReservationStatus.Confirmed), PreselectionRequestId = Guid.NewGuid(), PreselectionRequestHash = "test",
            SelectionRevisions = [new ReservationSelectionRevision { Revision = 1, RequestId = Guid.NewGuid(), RequestHash = "test",
                ActorUserId = 1001, ChangedAt = DateTime.UtcNow, Lines = [new ReservationSelectionLine { ItemId = 1001, Name = "Meal",
                    Quantity = 2, InitialUnitPrice = 3, Note = "note" }] }] });
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Real repository ve transaction ile musteri sessiyasini yalniz test cihazina baglayir.</summary>
    private static ReservationSelectionManager SelectionService(ECafeDbContext db, IHttpContextAccessor? requestAccessor = null)
    {
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, "1001"),
            new(ClaimTypes.Role, "5"), new(AuthenticationClaimTypes.SessionVersion, "1"),
            new(AuthenticationClaimTypes.SessionId, "selection-device")], "test")) };
        var restaurants = new RestaurantRepository(db);
        var access = new ReservationSelectionAccess(new UserRepository(db), new UserRefreshTokenRepository(db),
            new BaseRepository<RolePermission>(db), restaurants, requestAccessor ?? Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == http), TimeProvider.System);
        return new(new ReservationRepository(db), restaurants, new TableRepository(db), new BaseRepository<ReservationSelectionRevision>(db),
            new BaseRepository<Item>(db), access, new Transactions(db), TimeProvider.System, PackageAccessFixture.For(db));
    }

    /// <summary>Paralel sorgunun biznes konfliktini neticeye cevirir; gozlenilmez xetalari gizletmir.</summary>
    private static async Task<BaseException?> AttemptSelectionAsync(ReservationSelectionManager service, SaveReservationSelectionRequest request)
    {
        try { await service.SaveAsync(2001, request, default); return null; }
        catch (BaseException error) { return error; }
    }
}
