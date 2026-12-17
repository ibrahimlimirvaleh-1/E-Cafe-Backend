using ECafe.Application.Common.Outbox;
using ECafe.Application.Services.Realtime;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Infrastructure.Services.Realtime;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresFact]
    public async Task RealtimeClaimFailureRollsBackLeaseWithoutSendingOrRollingBackTheBusinessWrite()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = database.Context(realtime: true))
        {
            (await seed.Orders.SingleAsync(row => row.Id == 1001)).StatusId = 2003;
            await seed.SaveChangesAsync();
        }
        var notifier = new Mock<IUserRealtimeNotifier>(MockBehavior.Strict);
        await using (var broken = database.Context(probe: new RealtimeClaimRollbackInterceptor()))
            await Assert.ThrowsAsync<InvalidOperationException>(() => new RealtimeOutboxProcessor(broken, notifier.Object, new(broken)).ProcessAsync(1));
        await using var verify = database.Context();
        var item = await verify.OutboxEvents.SingleAsync();
        Assert.Null(item.LockedUntil);
        Assert.Null(item.ProcessedAt);
        Assert.Equal(2003, (await verify.Orders.SingleAsync(row => row.Id == 1001)).StatusId);
        Assert.Equal(1, await new RealtimeOutboxProcessor(verify, Mock.Of<IUserRealtimeNotifier>(), new(verify)).ProcessAsync(1));
    }

    [StockPostgresFact]
    public async Task RealtimeLeaseReleasesDatabaseLocksDuringSendAndFencesALateFailedWorker()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = database.Context(realtime: true))
        {
            (await seed.Orders.SingleAsync(row => row.Id == 1001)).StatusId = 2003;
            await seed.SaveChangesAsync();
        }
        // Eyni hadisədə əvvəlki uzun transaction seçiminin row-lock təsirini müqayisə edir.
        await using (var baseline = database.Context())
        {
            await using var held = await baseline.Database.BeginTransactionAsync();
            await new ECafe.Infrastructure.Repositories.Outbox.OutboxBatchReader(baseline).ReadRealtimeAsync(1, DateTime.UtcNow, default);
            await using var competing = database.Context();
            var error = await Record.ExceptionAsync(() => competing.OutboxEvents
                .FromSqlRaw("SELECT * FROM audit.outbox_events FOR UPDATE NOWAIT").ToListAsync());
            var blocked = Assert.IsType<Npgsql.PostgresException>(error?.GetBaseException());
            Assert.Equal("55P03", blocked.SqlState);
            await held.RollbackAsync();
        }
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var first = database.Context();
        var slow = new Mock<IUserRealtimeNotifier>();
        slow.Setup(row => row.NotifyOrderChangedAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<OrderChangedEvent>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { Assert.Null(first.Database.CurrentTransaction); entered.TrySetResult(); await release.Task; throw new InvalidOperationException("Synthetic send failure"); });
        var pending = new RealtimeOutboxProcessor(first, slow.Object, new(first)).ProcessAsync(1);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var second = database.Context();
            Assert.Equal(0, await new RealtimeOutboxProcessor(second, Mock.Of<IUserRealtimeNotifier>(), new(second)).ProcessAsync(1));
            await using (var transaction = await second.Database.BeginTransactionAsync())
            {
                var locked = await second.OutboxEvents.FromSqlRaw("SELECT * FROM audit.outbox_events FOR UPDATE NOWAIT").ToListAsync();
                Assert.Single(locked);
                await transaction.CommitAsync();
            }
            second.ChangeTracker.Clear();
            await second.OutboxEvents.ExecuteUpdateAsync(update => update.SetProperty(row => row.LockedUntil, DateTime.UtcNow.AddSeconds(-1)));
            Assert.Equal(1, await new RealtimeOutboxProcessor(second, Mock.Of<IUserRealtimeNotifier>(), new(second)).ProcessAsync(1));
        }
        finally { release.TrySetResult(); }
        Assert.Equal(1, await pending);
        await using var verify = database.Context();
        var result = await verify.OutboxEvents.SingleAsync();
        Assert.NotNull(result.ProcessedAt);
        Assert.Null(result.LastError);
        Assert.Null(result.LockedUntil);
        Assert.Equal(0, result.RetryCount);
        Console.WriteLine("B3: held notifier had no DB transaction; another transaction acquired row NOWAIT; expired lease recovered; late old failure could not overwrite success.");
    }

    [StockPostgresFact]
    public async Task RealtimeSendSuccessBeforeAcknowledgementCanRecoverWithTheSameEventIdentity()
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = database.Context(realtime: true))
        {
            (await seed.Orders.SingleAsync(row => row.Id == 1001)).StatusId = 2003;
            await seed.SaveChangesAsync();
        }
        using var canceled = new CancellationTokenSource();
        var ids = new List<Guid>();
        var sender = new Mock<IUserRealtimeNotifier>();
        sender.Setup(row => row.NotifyOrderChangedAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<OrderChangedEvent>(), It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyCollection<int>, OrderChangedEvent, CancellationToken>((_, change, _) => { ids.Add(change.EventId); canceled.Cancel(); return Task.CompletedTask; });
        await using (var first = database.Context())
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new RealtimeOutboxProcessor(first, sender.Object, new(first)).ProcessAsync(1, canceled.Token));
        await using (var recovery = database.Context())
        {
            var pending = await recovery.OutboxEvents.SingleAsync();
            Assert.Null(pending.ProcessedAt);
            Assert.NotNull(pending.LockedUntil);
            pending.LockedUntil = DateTime.UtcNow.AddSeconds(-1);
            await recovery.SaveChangesAsync();
            var retry = new Mock<IUserRealtimeNotifier>();
            retry.Setup(row => row.NotifyOrderChangedAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<OrderChangedEvent>(), It.IsAny<CancellationToken>()))
                .Returns<IReadOnlyCollection<int>, OrderChangedEvent, CancellationToken>((_, change, _) => { ids.Add(change.EventId); return Task.CompletedTask; });
            Assert.Equal(1, await new RealtimeOutboxProcessor(recovery, retry.Object, new(recovery)).ProcessAsync(1));
        }
        Assert.Equal(2, ids.Count);
        Assert.Equal(ids[0], ids[1]);
        await using var verify = database.Context();
        Assert.NotNull((await verify.OutboxEvents.SingleAsync()).ProcessedAt);
        Assert.Equal(2003, (await verify.Orders.SingleAsync(row => row.Id == 1001)).StatusId);
    }
}
