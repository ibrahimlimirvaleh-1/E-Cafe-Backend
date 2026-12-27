using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Application.Services.AuditLog.Concrete;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task ManualSettlementPgParallelSameUuidCreatesOneImmutableReceipt()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        RecordManualPaymentRequest request;
        await using (var read = fixture.Context()) request = ManualSettlementPgCash(await ManualSettlementPgScope(read).ContextAsync(1001, default));
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = fixture.Context();
            return await ManualSettlementPgScope(db).RecordAsync(1001, request, default);
        })).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(results.Select(row => row.PaymentIds.Single()).Distinct());
        await using var verify = fixture.Context();
        Assert.Single(await verify.Payments.ToListAsync());
        Assert.Single(await verify.ManualSettlementOperations.ToListAsync());
        Assert.Equal(1, await PaymentPgAuditCountAsync(verify, AuditActions.ManualPaymentRecorded));
        Assert.Equal("4.00", (await ManualSettlementPgScope(verify).ContextAsync(1001, default)).RemainingAmount);
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgDifferentUuidCannotSpendSameBalanceTwice()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        ManualPaymentContext context;
        await using (var read = fixture.Context()) context = await ManualSettlementPgScope(read).ContextAsync(1001, default);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = fixture.Context();
            return await AttemptAsync(async () => { await ManualSettlementPgScope(db).RecordAsync(1001, ManualSettlementPgCash(context), default); });
        })).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(results, error => error == null);
        Assert.All(results.Where(error => error != null), error => Assert.Equal(ErrorCode.ManualPaymentChanged, Assert.IsType<BusinessRuleException>(error).Code));
        await using var verify = fixture.Context();
        Assert.Single(await verify.Payments.ToListAsync());
        Assert.Single(await verify.ManualSettlementOperations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgCashPosPartialAndHistoricalRecoveryRemainSeparate()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        RecordManualPaymentRequest request;
        DateTime cashAt;
        await using (var first = fixture.Context())
        {
            var service = ManualSettlementPgScope(first);
            request = ManualSettlementPgCash(await service.ContextAsync(1001, default));
            var receipt = await service.RecordAsync(1001, request, default);
            cashAt = receipt.RecordedAtUtc;
            Assert.Equal("7.00", receipt.ChangeAmount);
            Assert.Equal("4.00", receipt.RemainingAmount);
        }
        await using (var second = fixture.Context())
        {
            var service = ManualSettlementPgScope(second, 1003);
            var current = await service.ContextAsync(1001, default);
            await service.RecordAsync(1001, new(Guid.NewGuid(), current.BillFingerprint, "4.00", "0", "4", null, false, true), default);
        }
        await using var verify = fixture.Context();
        var after = await ManualSettlementPgScope(verify).ContextAsync(1001, default);
        Assert.Equal("7.00", after.PaidAmount);
        Assert.Equal("0.00", after.RemainingAmount);
        Assert.Equal("4.00", (await ManualSettlementPgScope(verify).ByRequestAsync(1001, request.RequestId, default)).RemainingAmount);
        var bill = (await new TableSessionRepository(verify).GetForBillingAsync(1001, false, default))!;
        TableSessionBillingPolicy.EnsureCanClose(bill);
        Assert.Null(bill.ClosedAt);
        Assert.Equal(2, await verify.Payments.CountAsync());
        Assert.Equal(cashAt, (await verify.Payments.SingleAsync(row => row.PaymentMethodId == ManualPaymentPolicy.CashMethodId)).PaidAt);
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgAuditFailureRollsBackPaymentsAndReceiptTogether()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        RecordManualPaymentRequest request;
        await using (var read = fixture.Context())
        {
            read.Payments.Add(LegacyTestBillPaymentFixture.Create(1001, 1001, 7));
            await read.SaveChangesAsync();
            var bill = await ManualSettlementPgScope(read).ContextAsync(1001, default);
            Assert.True(bill.CanRecord);
            Assert.Equal("7.00", bill.RemainingAmount);
            request = ManualSettlementPgCash(bill);
        }
        await using (var failing = fixture.Context(new PaymentPgSaveFailure(AuditActions.ManualPaymentRecorded)))
            await Assert.ThrowsAsync<DbUpdateException>(() => ManualSettlementPgScope(failing).RecordAsync(1001, request, default));
        await using (var verify = fixture.Context())
        {
            var pending = Assert.Single(await verify.Payments.ToListAsync());
            Assert.Equal(ProviderOperationStatus.Pending, pending.ProviderStatus);
            Assert.Equal(StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Pending), pending.PaymentStatusId);
            Assert.Empty(await verify.ManualSettlementOperations.ToListAsync());
            Assert.Equal(0, await PaymentPgAuditCountAsync(verify, AuditActions.ManualPaymentRecorded));
        }
        await using var retry = fixture.Context();
        var service = ManualSettlementPgScope(retry);
        var cash = await service.RecordAsync(1001, request, default);
        Assert.Equal(cash.PaymentIds, (await service.RecordAsync(1001, request, default)).PaymentIds);
        var current = await service.ContextAsync(1001, default);
        var pos = await service.RecordAsync(1001, new(Guid.NewGuid(), current.BillFingerprint, "4.00",
            "0", "4", null, false, true), default);
        Assert.Equal("0.00", pos.RemainingAmount);
        await using var settled = fixture.Context();
        var simulation = await settled.Payments.SingleAsync(row => row.IsTest);
        Assert.Equal(ProviderOperationStatus.Cancelled, simulation.ProviderStatus);
        Assert.Equal(StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Cancelled), simulation.PaymentStatusId);
        Assert.Null(simulation.PaidAt);
        Assert.Equal(2, await settled.Payments.CountAsync(row => row.IsManual));
        Assert.Equal(2, await settled.ManualSettlementOperations.CountAsync());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgAssignmentRevokedDuringTableWaitDeniesWrite()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var owner = fixture.Context();
        await using var transaction = await owner.Database.BeginTransactionAsync();
        await new TableRepository(owner).AcquireReservationLockAsync(1001, 1001);
        var signal = new PaymentPgLockSignal();
        await using var blocked = fixture.Context(signal);
        var service = ManualSettlementPgScope(blocked);
        var body = ManualSettlementPgCash(await service.ContextAsync(1001, default));
        var pending = Task.Run(() => AttemptAsync(async () => { await service.RecordAsync(1001, body, default); }));
        try
        {
            await signal.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await using var edit = fixture.Context();
            (await edit.UserRestaurants.SingleAsync(row => row.UserId == 1004)).IsActive = false;
            await edit.SaveChangesAsync();
        }
        finally { await transaction.RollbackAsync(); }
        Assert.IsType<ECafe.Application.Common.Exceptions.ForbiddenException>(await pending.WaitAsync(TimeSpan.FromSeconds(20)));
        await using var verify = fixture.Context();
        Assert.Empty(await verify.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgJsonbReplayAndClosedBillDoNotReevaluateHistoricalWrite()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        RecordManualPaymentRequest request;
        int id;
        await using (var db = fixture.Context())
        {
            var service = ManualSettlementPgScope(db);
            var context = await service.ContextAsync(1001, default);
            request = new(Guid.NewGuid(), context.BillFingerprint, "7.00", "7", "0", "50", true, false);
            id = (await service.RecordAsync(1001, request, default)).PaymentIds.Single();
        }
        await using (var close = fixture.Context())
        {
            var session = await close.TableSessions.SingleAsync();
            session.StatusId = StatusIds.TableSession(TableSessionStatus.Closed);
            session.ClosedAt = DateTime.UtcNow;
            await close.SaveChangesAsync();
        }
        await using var replay = fixture.Context();
        Assert.Equal(id, (await ManualSettlementPgScope(replay).RecordAsync(1001, request, default)).PaymentIds.Single());
        Assert.False((await ManualSettlementPgScope(replay).ContextAsync(1001, default)).CanRecord);
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgFinancialReceiptsCountActualMoneyNotReceivedNotes()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var db = fixture.Context();
        var service = ManualSettlementPgScope(db);
        var context = await service.ContextAsync(1001, default);
        await service.RecordAsync(1001, new(Guid.NewGuid(), context.BillFingerprint, "7.00", "7", "0", "50", true, false), default);
        var data = await new ECafe.Infrastructure.Repositories.Dashboard.DashboardRepository(db).GetReportAsync(
            new(1001, RoleCode.SuperAdmin, 1001, false),
            DashboardPeriodPolicy.Resolve("today", null, null, "Asia/Baku", DateTimeOffset.UtcNow),
            DashboardReportKind.Payments, null, "all", 1, false, default);
        Assert.Equal(7m, data.Totals.CollectedAmount);
        Assert.Equal(1, data.Totals.ReceiptCount);
        Assert.Single(data.Payments);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgDatabaseRejectsInconsistentPhysicalReceipt()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var db = fixture.Context();
        var id = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO billing.payments
                (restaurant_id, table_session_id, amount, payment_method_id, payment_status_id,
                 bill_fingerprint, is_manual, manual_request_id, cash_received_amount, created_by_user_id,
                 paid_at, currency_code, is_test, provider_status, requires_refund, "CreatedBy", "IsDeleted")
            VALUES (1001, 1001, 3, 4001, 3002, 'test', true, {id}, 2, 1004, now(), 'AZN', false, 0, false, '', false)
            """));
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("payments_manual_record_check", error.ConstraintName);
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgDowngradeGuardPreservesRecordedHistory()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var db = fixture.Context();
        var service = ManualSettlementPgScope(db);
        await service.RecordAsync(1001, ManualSettlementPgCash(await service.ContextAsync(1001, default)), default);
        var migration = new ECafe.Infrastructure.Migrations.AddManualSessionPayments();
        var sql = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(migration.DownOperations.First());
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql.Sql));
        Assert.Equal("P0001", error.SqlState);
        Assert.Single(await db.Payments.ToListAsync());
        Assert.Single(await db.ManualSettlementOperations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgMigrationPreservesLegacyPaidRows()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using var db = fixture.Context();
        var migrations = db.Database.GetMigrations().ToArray();
        var current = migrations.Single(name => name.EndsWith("_AddManualSessionPayments", StringComparison.Ordinal));
        var previous = migrations[Array.IndexOf(migrations, current) - 1];
        Assert.EndsWith("_AddManualSessionPayments", current);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                "MigrationId" character varying(150) NOT NULL PRIMARY KEY,
                "ProductVersion" character varying(32) NOT NULL
            )
            """);
        var migrator = db.GetService<IMigrator>();
        await db.Database.ExecuteSqlRawAsync(migrator.GenerateScript(current, previous, MigrationsSqlGenerationOptions.NoTransactions));
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO billing.payments
                (restaurant_id, table_session_id, amount, payment_method_id, payment_status_id,
                 bill_fingerprint, created_by_user_id, paid_at, provider_name, provider_ref,
                 currency_code, is_test, provider_status, requires_refund, "CreatedBy", "IsDeleted")
            VALUES (1001, 1001, 2, 4003, 3002, 'legacy', 1004, now(), 'simulation', 'old-reference',
                    'AZN', true, 0, false, '', false)
            """);
        await db.Database.ExecuteSqlRawAsync(migrator.GenerateScript(previous, current, MigrationsSqlGenerationOptions.NoTransactions));
        var old = await db.Payments.SingleAsync();
        Assert.Equal(2m, old.Amount);
        Assert.Equal("old-reference", old.ProviderRef);
        Assert.False(old.IsManual);
        Assert.Null(old.CashReceivedAmount);
        Assert.Null(old.ManualRequestId);
        Assert.NotNull(old.PaidAt);
        Assert.Empty(await db.ManualSettlementOperations.ToListAsync());
    }

    [StockPostgresFact]
    public async Task ManualSettlementPgPhysicalReceiptCannotBeSettledWithSimulationMoney()
    {
        await using var fixture = await ManualSettlementPgDatabaseAsync();
        await using (var db = fixture.Context())
        {
            var service = ManualSettlementPgScope(db);
            await service.RecordAsync(1001, ManualSettlementPgCash(await service.ContextAsync(1001, default)), default);
        }
        await using var attempt = fixture.Context();
        var old = PaymentPgScope(attempt, 1004).Bill;
        Assert.False((await old.GetAsync(1001, default)).CanPay);
        Assert.Equal(ErrorCode.SessionBillInvalid, (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            old.CheckoutAsync(1001, Guid.NewGuid().ToString("D"), default))).Code);
        Assert.True((await ManualSettlementPgScope(attempt).ContextAsync(1001, default)).CanRecord);
        Assert.Single(await attempt.Payments.ToListAsync());
    }

    /// <summary>Hazır GUID-li PG fixture-inə iki əməkdaşın canlı cihaz sessiyasını əlavə edir.</summary>
    private static async Task<Database> ManualSettlementPgDatabaseAsync()
    {
        var fixture = await PaymentPgDatabaseAsync(bill: true);
        await using var db = fixture.Context();
        db.UserRefreshTokens.AddRange(new[] { 1003, 1004 }.Select(id => new UserRefreshToken {
            UserId = id, TokenHash = "manual-" + id, SessionId = "manual-device", ExpiresAt = DateTime.UtcNow.AddDays(1) }));
        await db.SaveChangesAsync();
        return fixture;
    }

    /// <summary>Real istifadəçi/masa SQL kilidi, EF repository və transactional audit ilə xidmət yaradır.</summary>
    private static ManualSettlementManager ManualSettlementPgScope(ECafeDbContext db, int actor = 1004)
    {
        var role = actor == 1003 ? RoleCode.Manager : RoleCode.Waiter;
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", actor.ToString()), new Claim(ClaimTypes.Role, ((int)role).ToString()),
            new Claim("sessionId", "manual-device"), new Claim("sessionVersion", "0")], "test")) };
        http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1001";
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = ((int)role).ToString();
        var accessor = Mock.Of<IHttpContextAccessor>(row => row.HttpContext == http);
        var config = new ConfigurationBuilder().Build();
        var mapper = Mock.Of<IMapper>();
        var audit = new AuditLogManager(accessor, mapper, config, new BaseRepository<AuditLog>(db), new BaseRepository<OutboxEvent>(db));
        return new(accessor, mapper, config, new TableSessionRepository(db), new BaseRepository<Payment>(db),
            new BaseRepository<ManualSettlementOperation>(db), new TableRepository(db), new UserRepository(db),
            new UserRestaurantRepository(db), new UserRefreshTokenRepository(db), new BaseRepository<RolePermission>(db),
            new PaymentPgTransactions(db, Mock.Of<INotificationChangeDispatcher>()), TimeProvider.System, audit);
    }

    /// <summary>7 AZN hesab üçün yalnız 3 AZN faktiki nağd və 10 AZN alınmış əskinas cəhdi qurur.</summary>
    private static RecordManualPaymentRequest ManualSettlementPgCash(ManualPaymentContext context)
        => new(Guid.NewGuid(), context.BillFingerprint, context.RemainingAmount, "3", "0", "10", true, false);
}
