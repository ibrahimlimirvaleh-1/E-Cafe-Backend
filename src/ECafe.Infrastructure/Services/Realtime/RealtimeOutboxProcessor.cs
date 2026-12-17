using System.Text.Json;
using ECafe.Application.Common.Outbox;
using ECafe.Application.Services.Realtime;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Outbox;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services.Realtime;

public sealed class RealtimeOutboxProcessor(ECafeDbContext context, IUserRealtimeNotifier notifier, OrderRealtimeRecipients recipients)
{
    private readonly OutboxBatchReader _outboxBatches = new(context);

    /// <summary>Qısa transaction ilə lease alır; şəbəkə çatdırılmasını DB kilidindən ayırır və yalnız həmin lease-in nəticəsini təsdiqləyir.</summary>
    public async Task<int> ProcessAsync(int batchSize, CancellationToken token = default)
    {
        batchSize = Math.Clamp(batchSize, 1, 100);
        var now = DateTime.UtcNow;
        // PostgreSQL timestamptz mikrosaniyə dəqiqliyindədir; lease müqayisəsi eyni dəyəri istifadə edir.
        var lease = new DateTime((now.AddSeconds(5 * batchSize + 35).Ticks / 10) * 10, DateTimeKind.Utc);
        List<OutboxEvent> events;
        await using (var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null)
        {
            events = await _outboxBatches.ReadRealtimeAsync(batchSize, now, token);
            foreach (var item in events) item.LockedUntil = lease;
            await context.SaveChangesAsync(token);
            if (transaction != null) await transaction.CommitAsync(token);
        }
        if (context.Database.IsRelational())
            foreach (var item in events) context.Entry(item).State = EntityState.Detached;
        foreach (var item in events)
        {
            token.ThrowIfCancellationRequested();
            string? error = null;
            var delivered = true;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await DeliverAsync(item, timeout.Token);
            }
            catch (JsonException)
            {
                error = "InvalidRealtimePayload";
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                delivered = false;
                error = "RealtimeDeliveryFailed";
            }
            await FinalizeAsync(item, lease, delivered, error, token);
        }
        return events.Count;
    }

    /// <summary>Lease dəyişibsə köhnə worker yeni nəticəni poza bilmir; uğursuz siqnal eyni event ID ilə retry üçün qalır.</summary>
    private async Task FinalizeAsync(OutboxEvent item, DateTime lease, bool delivered, string? error, CancellationToken token)
    {
        DateTime? processedAt = delivered ? DateTime.UtcNow : null;
        var retries = delivered ? item.RetryCount : Math.Min(item.RetryCount + 1, 1000);
        DateTime? nextAttempt = delivered ? null : DateTime.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, Math.Min(retries, 9))));
        var owned = context.OutboxEvents.Where(row => row.Id == item.Id && row.ProcessedAt == null && row.LockedUntil == lease);
        if (context.Database.IsRelational())
            await owned.ExecuteUpdateAsync(update => update.SetProperty(row => row.ProcessedAt, processedAt)
                .SetProperty(row => row.LockedUntil, nextAttempt).SetProperty(row => row.RetryCount, retries)
                .SetProperty(row => row.LastError, error), token);
        else if (await owned.SingleOrDefaultAsync(token) is { } current)
        {
            current.ProcessedAt = processedAt;
            current.LockedUntil = nextAttempt;
            current.RetryCount = retries;
            current.LastError = error;
            await context.SaveChangesAsync(token);
        }
    }

    /// <summary>DB oxumasının tamamlanmasını gözləyir; yalnız şəbəkə siqnalının gözləməsini məhdudlaşdırır və qiymət göndərmir.</summary>
    private async Task DeliverAsync(OutboxEvent item, CancellationToken token)
    {
        if (item.EventType == OutboxEventTypes.OrderRealtimeRequested)
        {
            var payload = JsonSerializer.Deserialize<OrderRealtimePayload>(item.Payload);
            if (payload == null || payload.RestaurantId <= 0 || payload.TableSessionId is <= 0 || payload.OrderId is <= 0)
                throw new JsonException();
            var users = await recipients.ResolveAsync(payload, token);
            token.ThrowIfCancellationRequested();
            if (users.Length > 0) await notifier.NotifyOrderChangedAsync(users,
                new OrderChangedEvent(item.Id, payload.RestaurantId, payload.TableSessionId, payload.OrderId, item.OccurredAt), token).WaitAsync(token);
        }
        else
        {
            var payload = JsonSerializer.Deserialize<NotificationRealtimePayload>(item.Payload);
            if (payload == null || payload.UserId <= 0) throw new JsonException();
            var active = await context.Users.AnyAsync(user => user.Id == payload.UserId && user.IsActive, token);
            token.ThrowIfCancellationRequested();
            if (active)
                await notifier.NotifyNotificationsChangedAsync(payload.UserId, token).WaitAsync(token);
        }
    }
}
