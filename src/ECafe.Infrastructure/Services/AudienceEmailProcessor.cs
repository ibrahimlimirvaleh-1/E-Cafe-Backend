using ECafe.Application.Common.Configuration;
using ECafe.Application.Services;
using ECafe.Application.Services.Notification;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Services.Campaigns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ECafe.Infrastructure.Services;

public sealed class AudienceEmailProcessor(ECafeDbContext context, IEmailService email, CampaignEmailPreferences preferences,
    IConfiguration configuration, TimeProvider clock)
{
    /// <summary>Email-i qisa claim ve fenced finalize ile catdirir; sebeke boyu transaction saxlamir, SMTP exactly-once vedi vermir.</summary>
    public async Task<int> SendAsync(int batchSize, CancellationToken token)
    {
        var sent = 0;
        for (var index = 0; index < Math.Clamp(batchSize, 1, 20); index++)
        {
            var claim = await ClaimAsync(token);
            if (claim is null) break;
            try
            {
                var notification = await context.Notifications.AsNoTracking().Include(row => row.User)
                    .SingleOrDefaultAsync(row => row.Id == claim.NotificationId, token);
                if (notification is null || claim.Attempts > 5 || !await EligibleAsync(claim.Kind, notification, token))
                {
                    await FinishAsync(claim, false, "Suppressed", token);
                    continue;
                }
                var body = ComposeBody(claim.Kind, notification);
                if (!await EligibleAsync(claim.Kind, notification, token))
                {
                    await FinishAsync(claim, false, "Suppressed", token);
                    continue;
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                await email.SendAsync(notification.User.Email.Trim(), notification.Title, body, timeout.Token);
                await FinishAsync(claim, true, null, token);
                sent++;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                await RetryAsync(claim, token);
            }
        }
        return sent;
    }

    /// <summary>Bir catdirilmani SKIP LOCKED ile claim edir; leaseId gecikmis worker-in yeni lease-i ezmesini bloklayir.</summary>
    private async Task<AudienceEmailDelivery?> ClaimAsync(CancellationToken token)
    {
        context.ChangeTracker.Clear();
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null;
        var row = context.Database.IsNpgsql()
            ? (await context.AudienceEmailDeliveries.FromSqlInterpolated($"""
                SELECT * FROM notification.audience_email_deliveries WHERE "CompletedAt" IS NULL
                AND ("NextAttemptAt" IS NULL OR "NextAttemptAt" <= {now})
                AND ("LockedUntil" IS NULL OR "LockedUntil" <= {now})
                ORDER BY "NotificationId" LIMIT 1 FOR UPDATE SKIP LOCKED
                """).ToListAsync(token)).SingleOrDefault()
            : await context.AudienceEmailDeliveries.Where(row => row.CompletedAt == null &&
                (row.NextAttemptAt == null || row.NextAttemptAt <= now) && (row.LockedUntil == null || row.LockedUntil <= now))
                .OrderBy(row => row.NotificationId).FirstOrDefaultAsync(token);
        if (row is null) return null;
        row.Attempts++;
        row.LeaseId = Guid.NewGuid();
        row.LockedUntil = now.AddMinutes(5);
        await context.SaveChangesAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
        context.ChangeTracker.Clear();
        return row;
    }

    /// <summary>Her email oncesi hesab, rol, support icazesi, public restoran ve marketing imtinasini canli yoxlayir.</summary>
    private Task<bool> EligibleAsync(string kind, Notification notification, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(notification.User.Email)) return Task.FromResult(false);
        if (kind == AudienceNotificationKinds.SupportRequest)
            return AudienceNotificationEligibility.CanReceiveSupportAsync(context, notification.UserId, notification.RelatedEntityId, token);
        if (kind != AudienceNotificationKinds.RestaurantDiscovery) return Task.FromResult(false);
        return CanEmailDiscoveryAsync(notification, token);
    }

    /// <summary>Marketing imtinasi yeni restoran email-ine de tetbiq olunur; support ve tehlukesizlik email-i deyismir.</summary>
    private async Task<bool> CanEmailDiscoveryAsync(Notification notification, CancellationToken token)
        => !await context.CampaignEmailPreferences.AnyAsync(row => row.UserId == notification.UserId && !row.EmailEnabled, token) &&
            await AudienceNotificationEligibility.CanReceiveDiscoveryAsync(context, notification.UserId, notification.RestaurantId, token);

    /// <summary>Yalniz trusted origin ve server ID-den kecid qurur; support metni/sekli hec vaxt email-e daxil olmur.</summary>
    private string ComposeBody(string kind, Notification notification)
    {
        if (!Uri.TryCreate(configuration[AuthenticationConfigurationKeys.FrontendBaseUrl], UriKind.Absolute, out var origin) ||
            origin.UserInfo.Length > 0 || origin.Query.Length > 0 || origin.Fragment.Length > 0 || origin.AbsolutePath != "/" ||
            (origin.Scheme != Uri.UriSchemeHttps && !(origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)))
            throw new InvalidOperationException("A trusted frontend origin is required.");
        var host = origin.GetLeftPart(UriPartial.Authority);
        if (kind == AudienceNotificationKinds.SupportRequest)
            return $"{notification.Message}\n\n{host}/admin/support-requests?threadId={notification.RelatedEntityId}";
        return $"{notification.Message}\n\n{host}/restaurants/{notification.RestaurantId}\n\n" +
            $"{host}/campaign-email/unsubscribe#token={Uri.EscapeDataString(preferences.CreateUnsubscribeToken(notification.UserId))}";
    }

    /// <summary>Yalniz oz lease-inin yekununu yazir; tamamlanan niyyet avtomatik yeniden gonderilmir.</summary>
    private async Task FinishAsync(AudienceEmailDelivery claim, bool sent, string? reason, CancellationToken token)
    {
        var row = await OwnedAsync(claim, token);
        if (row is null) return;
        row.CompletedAt = clock.GetUtcNow().UtcDateTime;
        row.SentAt = sent ? row.CompletedAt : null;
        row.ErrorCode = reason;
        row.LockedUntil = null;
        row.LeaseId = null;
        await SaveLeaseAsync(token);
    }

    /// <summary>Melum olmayan transport neticesinde eyni niyyeti bounded backoff ile saxlayir, provider metnini loglamir.</summary>
    private async Task RetryAsync(AudienceEmailDelivery claim, CancellationToken token)
    {
        var row = await OwnedAsync(claim, token);
        if (row is null) return;
        var now = clock.GetUtcNow().UtcDateTime;
        row.ErrorCode = "DeliveryFailed";
        row.CompletedAt = row.Attempts >= 5 ? now : null;
        row.NextAttemptAt = now.AddSeconds(30 * Math.Pow(2, Math.Min(row.Attempts - 1, 5)));
        row.LockedUntil = null;
        row.LeaseId = null;
        await SaveLeaseAsync(token);
    }

    /// <summary>Yeni worker-e kecmis lease-i kohne worker-in ack/retry ile deyismesine icaze vermir.</summary>
    private async Task<AudienceEmailDelivery?> OwnedAsync(AudienceEmailDelivery claim, CancellationToken token)
    {
        context.ChangeTracker.Clear();
        return await context.AudienceEmailDeliveries.SingleOrDefaultAsync(row => row.NotificationId == claim.NotificationId &&
            row.LeaseId == claim.LeaseId && row.CompletedAt == null, token);
    }

    /// <summary>Finalize zamani lease deyisibse optimistic concurrency qalib worker-in neticesini qoruyur.</summary>
    private async Task SaveLeaseAsync(CancellationToken token)
    {
        try { await context.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { context.ChangeTracker.Clear(); }
    }
}
