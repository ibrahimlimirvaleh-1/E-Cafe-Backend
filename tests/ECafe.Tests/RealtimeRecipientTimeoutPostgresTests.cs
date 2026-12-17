using ECafe.Application.Common.Outbox;
using ECafe.Application.Services.Realtime;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Services.Realtime;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [StockPostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealtimeRecipientReadTimeoutCompletesBeforeFinalizationAndKeepsRetry(bool notification)
    {
        await using var database = await Database.CreateAsync(1);
        await using (var seed = database.Context(realtime: !notification))
        {
            if (notification)
                seed.OutboxEvents.Add(new OutboxEvent { Id = Guid.NewGuid(), AggregateType = "SyntheticTimeout",
                    EventType = OutboxEventTypes.NotificationRealtimeRequested, AggregateId = 1001,
                    Payload = "{\"UserId\":1001}", OccurredAt = DateTime.UtcNow });
            else
                (await seed.Orders.SingleAsync(row => row.Id == 1001)).StatusId = 2003;
            await seed.SaveChangesAsync();
        }
        var held = new HeldRealtimeRecipientQuery();
        await using var db = database.Context(probe: held);
        var notifier = new Mock<IUserRealtimeNotifier>();
        var processing = new RealtimeOutboxProcessor(db, notifier.Object, new(db)).ProcessAsync(1);
        var completedBeforeRead = false;
        Exception? failure = null;
        try
        {
            await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromMilliseconds(5500));
            completedBeforeRead = processing.IsCompleted;
        }
        finally
        {
            held.Release.TrySetResult();
            failure = await Record.ExceptionAsync(() => processing.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        Assert.Null(failure);
        Assert.False(completedBeforeRead);
        notifier.VerifyNoOtherCalls();
        var pending = await db.OutboxEvents.SingleAsync();
        var originalId = pending.Id;
        Assert.Null(pending.ProcessedAt);
        Assert.Equal(1, pending.RetryCount);
        Assert.Equal("RealtimeDeliveryFailed", pending.LastError);
        Assert.NotNull(pending.LockedUntil);
        pending.LockedUntil = null;
        await db.SaveChangesAsync();
        Assert.Equal(1, await new RealtimeOutboxProcessor(db, notifier.Object, new(db)).ProcessAsync(1));
        db.ChangeTracker.Clear();
        var result = await db.OutboxEvents.SingleAsync();
        Assert.Equal(originalId, result.Id);
        Assert.NotNull(result.ProcessedAt);
        Assert.Null(result.LastError);
        Assert.Null(result.LockedUntil);
        Assert.Equal(1, result.RetryCount);
        if (notification)
            notifier.Verify(row => row.NotifyNotificationsChangedAsync(1001, It.IsAny<CancellationToken>()), Times.Once);
        else
            notifier.Verify(row => row.NotifyOrderChangedAsync(It.IsAny<IReadOnlyCollection<int>>(),
                It.Is<OrderChangedEvent>(value => value.EventId == originalId), It.IsAny<CancellationToken>()), Times.Once);
    }
}
