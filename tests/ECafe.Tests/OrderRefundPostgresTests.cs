using System.Security.Claims;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Payments;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Application.Services.Payments.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Services.Payments;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task OrderRefundOpposingParallelTerminalResultsCannotOverwriteTheFirstDecision()
    {
        await using var f = await RefundDatabaseAsync();
        int refundId;
        await using (var write = f.Context())
        {
            var service = RefundService(write);
            refundId = (await service.CreateAsync(1001, 1001, await RefundRequestAsync(service), default)).Id;
        }
        var audit = new Mock<IAuditLogService>();
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(RefundService(a, audit: audit).SimulateAsync(1001, 1001, refundId, "succeeded", default),
            RefundService(b, audit: audit).SimulateAsync(1001, 1001, refundId, "failed", default)).WaitAsync(TimeSpan.FromSeconds(25));
        Assert.Equal(results[0].Status, results[1].Status);
        Assert.Equal(results[0].Summary, results[1].Summary);
        Assert.Single(audit.Invocations, call => Equals(call.Arguments[1], OrderRefundAuditActions.Updated));
        await using var read = f.Context();
        Assert.Single(await read.OrderRefunds.ToListAsync());
        Assert.Equal(40, (await read.Payments.SingleAsync()).Amount);
    }

    [StockPostgresFact]
    public async Task OrderRefundWaitingCreateRechecksTheManagerAssignmentAfterTheTableLock()
    {
        await using var f = await RefundDatabaseAsync();
        await using var caller = f.Context();
        var gateway = new OrderRefundTestGateway();
        var service = RefundService(caller, gateway);
        var request = await RefundRequestAsync(service);
        await using var blocker = f.Context();
        await using var transaction = await blocker.Database.BeginTransactionAsync();
        await new TableRepository(blocker).AcquireReservationLockAsync(1001, 1001, default);
        var waiting = service.CreateAsync(1001, 1001, request, default);
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);
        await using (var revoke = f.Context())
        {
            (await revoke.UserRestaurants.SingleAsync(row => row.UserId == 1092)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        await transaction.CommitAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => waiting);
        Assert.Equal(0, gateway.Submits);
        await using var read = f.Context();
        Assert.Empty(await read.OrderRefunds.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OrderRefundNewCheckoutCapturesPaidLinesAndSupportsRefundWithoutBackfill()
    {
        await using var f = await RefundDatabaseAsync();
        await using (var prepare = f.Context())
        {
            prepare.Payments.Remove(await prepare.Payments.SingleAsync());
            var session = await prepare.TableSessions.SingleAsync(row => row.Id == 1001);
            session.StatusId = 7001;
            session.ClosedAt = null;
            await prepare.SaveChangesAsync();
        }
        int paymentId;
        await using (var db = f.Context())
        {
            var billing = WalkInBilling(db);
            paymentId = (await billing.CheckoutAsync(1001, Guid.NewGuid().ToString("D"), default)).Id;
            await billing.SimulateAsync(1001, paymentId, ProviderOperationStatus.Succeeded, default);
        }
        await using var read = f.Context();
        var paid = await read.Payments.SingleAsync();
        Assert.Equal(40, paid.Amount);
        Assert.Equal(2, OrderPaymentSnapshotPolicy.Read(paid)!.Count);
        var service = RefundService(read);
        var quote = await service.QuoteAsync(1001, 1001, new(paymentId, [new(1101, 1)]), default);
        Assert.Equal(12, quote.Amount);
        Assert.True((await service.GetContextAsync(1001, 1001, default)).Capability.CanCreate);
    }

    [StockPostgresFact]
    public async Task OrderRefundMigrationRoundtripPreservesLegacyAndRefusesFinancialHistoryLoss()
    {
        await using var f = await ItemCancellationDatabaseAsync();
        await using var db = f.Context();
        var assembly = db.GetService<IMigrationsAssembly>();
        var entry = assembly.Migrations.Single(pair => pair.Key.EndsWith("_AddManagerOrderRefunds", StringComparison.Ordinal));
        var migration = assembly.CreateMigration(entry.Value, db.Database.ProviderName!);
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(migration.DownOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.OrderRefunds.ToListAsync());
        Assert.Equal(9, await db.OrderItems.Where(row => row.OrderId == 1001).SumAsync(row => row.LineTotal));
        db.Payments.Add(new Payment { RestaurantId = 1001, TableSessionId = 1001, CreatedByUserId = 1001, Amount = 9,
            CurrencyCode = "AZN", PaymentMethodId = 4003, PaymentStatusId = 3002, PaidAt = DateTime.UtcNow,
            IsTest = true, BillFingerprint = "test", OrderLineSnapshotJson = "[]" });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(generator.Generate(migration.DownOperations).First().CommandText));
        Assert.Equal(9, (await db.Payments.SingleAsync()).Amount);
    }

    [StockPostgresFact]
    public async Task OrderRefundDatabaseUniqueActiveGuardStillAppliesToSoftDeletedHistory()
    {
        await using var f = await RefundDatabaseAsync();
        await using (var db = f.Context())
        {
            var service = RefundService(db);
            var row = await service.CreateAsync(1001, 1001, await RefundRequestAsync(service), default);
            var entity = await db.OrderRefunds.SingleAsync();
            entity.IsDeleted = true;
            await db.SaveChangesAsync();
            Assert.Equal(12, (await service.GetAsync(1001, 1001, row.Id, default)).Summary.ReservedRefundAmount);
        }
        await using var bypass = f.Context();
        bypass.OrderRefunds.Add(new OrderRefund { RestaurantId = 1001, OrderId = 1001, TableSessionId = 1001,
            SourcePaymentId = 1901, ActorUserId = 1092, RequestId = Guid.NewGuid(), Amount = 12, CurrencyCode = "AZN",
            IsTest = true, State = OrderRefundState.Pending, RequestedAt = DateTime.UtcNow, LastCheckedAt = DateTime.UtcNow });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => bypass.SaveChangesAsync());
        Assert.Equal("23505", Assert.IsType<Npgsql.PostgresException>(error.InnerException).SqlState);
    }

    [StockPostgresFact]
    public async Task OrderRefundSuccessfulTwelveKeepsOriginalFortyAndStockAndSessionImmutable()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        var service = RefundService(db);
        var request = await RefundRequestAsync(service);
        var pending = await service.CreateAsync(1001, 1001, request, default);
        Assert.Equal("pending", pending.Status);
        Assert.Equal(new OrderRefundSummary(40, 0, 12, 40, 28), pending.Summary);
        var success = await service.SimulateAsync(1001, 1001, pending.Id, "succeeded", default);
        Assert.Equal(new OrderRefundSummary(40, 12, 0, 28, 28), success.Summary);
        var terminal = await service.SimulateAsync(1001, 1001, pending.Id, "failed", default);
        Assert.Equal("succeeded", terminal.Status);
        var replay = await service.CreateAsync(1001, 1001, request, default);
        Assert.Equal(pending.Id, replay.Id);
        Assert.Equal("succeeded", replay.Status);
        var context = await service.GetContextAsync(1001, 1001, default);
        Assert.Equal(0, Assert.Single(context.Payments).Lines.Single(line => line.OrderItemId == 1101).RefundableQuantity);
        await using var read = f.Context();
        var payment = await read.Payments.SingleAsync();
        Assert.Equal(40, payment.Amount);
        Assert.Equal(3002, payment.PaymentStatusId);
        Assert.Null(payment.RefundedAt);
        Assert.False(payment.RequiresRefund);
        Assert.Equal(7002, (await read.TableSessions.SingleAsync(row => row.Id == 1001)).StatusId);
        Assert.Equal(2006, (await read.Orders.SingleAsync(row => row.Id == 1001)).StatusId);
        Assert.All(await read.OrderItems.ToListAsync(), line => Assert.Equal(0, line.CancelledQuantity));
        Assert.Equal(2m, (await read.InventoryItems.SingleAsync()).QuantityOnHand);
        Assert.Empty(await read.InventoryMovements.ToListAsync());
        Assert.Single(await read.OrderRefunds.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OrderRefundParallelSameRequestSubmitsAndAuditsExactlyOnce()
    {
        await using var f = await RefundDatabaseAsync();
        await using var quoteDb = f.Context();
        var request = await RefundRequestAsync(RefundService(quoteDb));
        var gateway = new OrderRefundTestGateway();
        var audit = new Mock<IAuditLogService>();
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(RefundService(a, gateway, audit).CreateAsync(1001, 1001, request, default),
            RefundService(b, gateway, audit).CreateAsync(1001, 1001, request, default)).WaitAsync(TimeSpan.FromSeconds(25));
        Assert.Equal(results[0].Id, results[1].Id);
        Assert.Equal(1, gateway.Submits);
        Assert.Single(audit.Invocations, call => Equals(call.Arguments[1], OrderRefundAuditActions.Requested));
        await using var read = f.Context();
        Assert.Single(await read.OrderRefunds.ToListAsync());
        Assert.Single(await read.OrderRefundLines.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OrderRefundParallelDifferentRequestsCannotReserveTheSamePaymentTwice()
    {
        await using var f = await RefundDatabaseAsync();
        await using var quoteDb = f.Context();
        var request = await RefundRequestAsync(RefundService(quoteDb));
        await using var a = f.Context();
        await using var b = f.Context();
        var results = await Task.WhenAll(TryRefundAsync(RefundService(a), request),
            TryRefundAsync(RefundService(b), request with { RequestId = Guid.NewGuid() })).WaitAsync(TimeSpan.FromSeconds(25));
        Assert.Single(results, result => result == null);
        Assert.Equal(ErrorCode.OrderRefundPending, Assert.Single(results.OfType<BusinessRuleException>()).Code);
        await using var read = f.Context();
        Assert.Single(await read.OrderRefunds.ToListAsync());
    }

    [StockPostgresFact]
    public async Task OrderRefundAuditFailureRollsBackReservationAndLinesBeforeAnyAdapterCall()
    {
        await using var f = await RefundDatabaseAsync();
        var audit = new Mock<IAuditLogService>();
        audit.Setup(item => item.RecordRestaurantActionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(),
            It.IsAny<string>(), It.IsAny<long?>(), It.IsAny<string?>())).ThrowsAsync(new InvalidOperationException("audit-test"));
        var gateway = new OrderRefundTestGateway();
        await using (var db = f.Context())
        {
            var service = RefundService(db, gateway, audit);
            var request = await RefundRequestAsync(service);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(1001, 1001, request, default));
        }
        Assert.Equal(0, gateway.Submits);
        await using var read = f.Context();
        Assert.Empty(await read.OrderRefunds.ToListAsync());
        Assert.Empty(await read.OrderRefundLines.ToListAsync());
        Assert.Equal(40, (await read.Payments.SingleAsync()).Amount);
    }

    [StockPostgresFact]
    public async Task OrderRefundTimeoutIsUnknownReservesCapacityAndUsesSameRequestLookup()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        var gateway = new OrderRefundTestGateway { Timeout = true };
        var service = RefundService(db, gateway);
        var request = await RefundRequestAsync(service);
        var unknown = await service.CreateAsync(1001, 1001, request, default);
        Assert.Equal("unknown", unknown.Status);
        Assert.Equal(0, unknown.Summary.CompletedRefundAmount);
        Assert.Equal(12, unknown.Summary.ReservedRefundAmount);
        var recovered = await service.GetByRequestAsync(1001, 1001, request.RequestId, default);
        Assert.Equal(unknown.Id, recovered.Id);
        await service.CreateAsync(1001, 1001, request, default);
        await service.RefreshAsync(1001, 1001, unknown.Id, default);
        Assert.Equal(1, gateway.Submits);
        Assert.Equal(1, gateway.Verifies);
        var blocked = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(1001, 1001,
            request with { RequestId = Guid.NewGuid() }, default));
        Assert.Equal(ErrorCode.OrderRefundPending, blocked.Code);
    }

    [StockPostgresFact]
    public async Task OrderRefundFailedReleasesQuantityButMakesOldQuoteStale()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        var service = RefundService(db);
        var request = await RefundRequestAsync(service);
        var row = await service.CreateAsync(1001, 1001, request, default);
        var failed = await service.SimulateAsync(1001, 1001, row.Id, "failed", default);
        Assert.Equal(new OrderRefundSummary(40, 0, 0, 40, 40), failed.Summary);
        var stale = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(1001, 1001,
            request with { RequestId = Guid.NewGuid() }, default));
        Assert.Equal(ErrorCode.OrderRefundQuoteChanged, stale.Code);
        var fresh = await RefundRequestAsync(service);
        Assert.NotEqual(row.Id, (await service.CreateAsync(1001, 1001, fresh, default)).Id);
    }

    [StockPostgresFact]
    public async Task OrderRefundWrongProviderResultNeverCountsAsCompleted()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        var service = RefundService(db, new OrderRefundTestGateway { WrongAmount = true });
        var row = await service.CreateAsync(1001, 1001, await RefundRequestAsync(service), default);
        Assert.Equal("unknown", row.Status);
        Assert.Equal(new OrderRefundSummary(40, 0, 12, 40, 28), row.Summary);
    }

    [StockPostgresFact]
    public async Task OrderRefundChangedRequestBodyCannotReplayTheSameUuid()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        var service = RefundService(db);
        var request = await RefundRequestAsync(service);
        await service.CreateAsync(1001, 1001, request, default);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateAsync(1001, 1001,
            request with { ManagerNote = "different details" }, default));
        Assert.Equal(ErrorCode.OrderRefundKeyConflict, error.Code);
    }

    [StockPostgresFact]
    public async Task OrderRefundActualManagerScopeAndRevocationProtectAllFinancialReads()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        foreach (var role in new[] { 1, 2, 4, 5, 6 })
            await Assert.ThrowsAsync<ForbiddenException>(() => RefundService(db, role: role).GetContextAsync(1001, 1001, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => RefundService(db).GetContextAsync(1002, 1001, default));
        await Assert.ThrowsAsync<NotFoundException>(() => RefundService(db).GetContextAsync(1001, 9999, default));
        await RefundService(db).GetContextAsync(1001, 1001, default);
        await using (var revoke = f.Context())
        {
            (await revoke.UserRestaurants.SingleAsync(row => row.UserId == 1092)).IsActive = false;
            await revoke.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ForbiddenException>(() => RefundService(db).GetContextAsync(1001, 1001, default));
    }

    [StockPostgresFact]
    public async Task OrderRefundLegacyPaymentWithoutAllocationIsExplicitlyUnavailable()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        (await db.Payments.SingleAsync()).OrderLineSnapshotJson = null;
        await db.SaveChangesAsync();
        var context = await RefundService(db).GetContextAsync(1001, 1001, default);
        Assert.False(context.Capability.CanCreate);
        Assert.Equal("allocationUnavailable", Assert.Single(context.Payments).BlockedCode);
        Assert.Empty(context.Payments[0].Lines);
    }

    [StockPostgresFact]
    public async Task OrderRefundForeignOrderLinesAndExcessQuantityAreRejectedByServer()
    {
        await using var f = await RefundDatabaseAsync();
        await using var db = f.Context();
        var service = RefundService(db);
        await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.BadRequestException>(() => service.QuoteAsync(1001, 1001, new(1901, [new(1002, 1)]), default));
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => service.QuoteAsync(1001, 1001, new(1901, [new(1101, 2)]), default));
        Assert.Equal(ErrorCode.OrderRefundLimitExceeded, error.Code);
    }

    /// <summary>Yalniz GUID-li lokal fixture-de odenilmis 40 AZN hesab ve canli menecer teyinati yaradir.</summary>
    private static async Task<Database> RefundDatabaseAsync()
    {
        var f = await ItemCancellationDatabaseAsync();
        await using var db = f.Context();
        db.Users.Add(new User { Id = 1092, RoleId = 3, Name = "Refund", Surname = "Manager", Email = "refund@example.test",
            Phone = "1092", Password = "not-real", IsActive = true });
        db.UserRestaurants.Add(new UserRestaurant { Id = 1092, UserId = 1092, RestaurantId = 1001, RoleId = 3, IsActive = true });
        var order = await db.Orders.Include(row => row.OrderItems).SingleAsync(row => row.Id == 1001);
        order.StatusId = 2006;
        order.ServedAt = DateTime.UtcNow;
        foreach (var line in order.OrderItems)
        {
            line.UnitPrice = line.UnitPriceSnapshot = line.Id == 1101 ? 12 : 14;
            line.LineTotal = line.UnitPriceSnapshot * line.Quantity;
        }
        var session = await db.TableSessions.SingleAsync(row => row.Id == order.TableSessionId);
        session.StatusId = 7002;
        session.ClosedAt = DateTime.UtcNow;
        var snapshot = order.OrderItems.OrderBy(line => line.Id).Select(line => new PaidOrderLine(order.Id, line.Id,
            line.NameSnapshot, line.Quantity, line.UnitPriceSnapshot, line.LineTotal)).ToList();
        db.Payments.Add(new Payment { Id = 1901, RestaurantId = 1001, TableSessionId = session.Id,
            CreatedByUserId = 1001, Amount = 40, CurrencyCode = "AZN", PaymentMethodId = 4003, PaymentStatusId = 3002,
            PaidAt = DateTime.UtcNow, ProviderName = "simulation", ProviderRef = "sim-test-payment", IsTest = true,
            BillFingerprint = new string('a', 64), OrderLineSnapshotJson = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        await db.SaveChangesAsync();
        return f;
    }

    /// <summary>Real repository/kilid ve saxta adapteri birlesdirir; hec bir xarici maliyye servisine qosulmur.</summary>
    private static OrderRefundManager RefundService(ECafeDbContext db, IOrderRefundGateway? gateway = null,
        Mock<IAuditLogService>? audit = null, int role = 3)
    {
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", "1092"), new Claim("restaurantId", "1001"), new Claim(ClaimTypes.Role, role.ToString())], "test")) };
        return new(Mock.Of<IHttpContextAccessor>(value => value.HttpContext == http), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            new WorkspaceOrderRepository(db), new TableSessionRepository(db), new OrderRefundRepository(db), new TableRepository(db),
            new Transactions(db), gateway ?? new SimulationPaymentGateway(),
            new PaymentRuntime(Options.Create(new PaymentOptions()), new("Testing")), TimeProvider.System,
            audit?.Object ?? Mock.Of<IAuditLogService>());
    }

    /// <summary>Her yeni emeliyyata server quote-u ve yeni UUID verir; replay testi eyni neticeni yeniden istifade edir.</summary>
    private static async Task<CreateOrderRefundRequest> RefundRequestAsync(OrderRefundManager service)
    {
        var quote = await service.QuoteAsync(1001, 1001, new(1901, [new(1101, 1)]), default);
        return new(Guid.NewGuid(), 1901, [new(1101, 1)], "Product issue", "Manager checked", quote.Amount, quote.QuoteFingerprint);
    }

    /// <summary>Paralel yarismada ugurlu ve bloklanmis sorqunu ayri qaytarir.</summary>
    private static async Task<Exception?> TryRefundAsync(OrderRefundManager service, CreateOrderRefundRequest request)
    {
        try { await service.CreateAsync(1001, 1001, request, default); return null; }
        catch (BusinessRuleException error) { return error; }
    }

    
}
