using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed partial class CampaignBroadcastProcessor
{
    public async Task<int> SendEmailsAsync(int batchSize, CancellationToken token)
    {
        var sent = 0;
        for (var index = 0; index < Math.Clamp(batchSize, 1, 20); index++)
        {
            var claim = await ClaimEmailAsync(token);
            if (claim is null) break;
            try
            {
                if (claim.EmailAttempts > 5)
                {
                    await FinishEmailAsync(claim, false, "AttemptsExhausted", token);
                    continue;
                }
                if (!await CanEmailAsync(claim.PublicationId, claim.UserId, token))
                {
                    await FinishEmailAsync(claim, false, "Suppressed", token);
                    continue;
                }
                var message = await composer.ComposeAsync(claim.PublicationId, claim.UserId, claim.Language, token);
                // Şəbəkə əməliyyatından dərhal əvvəl imtina və canlı yayım yenidən yoxlanılır.
                if (!await CanEmailAsync(claim.PublicationId, claim.UserId, token))
                {
                    await FinishEmailAsync(claim, false, "Suppressed", token);
                    continue;
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                await email.SendAsync(message.To, message.Subject, message.Body, timeout.Token);
                await FinishEmailAsync(claim, true, null, token);
                sent++;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                // SMTP cavabı, email ünvanı və imtina tokeni nə DB xətasına, nə loga yazılır.
                await RetryEmailAsync(claim, token);
            }
        }
        return sent;
    }

    /// <summary>Alıcını qısa transaction-da SKIP LOCKED ilə seçir; şəbəkə boyunca DB transaction saxlamadan beş dəqiqəlik lease qoyur.</summary>
    private async Task<CampaignBroadcastRecipient?> ClaimEmailAsync(CancellationToken token)
    {
        context.ChangeTracker.Clear();
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null;
        var row = context.Database.IsNpgsql()
            ? (await context.CampaignBroadcastRecipients.FromSqlInterpolated($"""
                SELECT * FROM notification.campaign_broadcast_recipients
                WHERE "EmailCompletedAt" IS NULL AND ("EmailNextAttemptAt" IS NULL OR "EmailNextAttemptAt" <= {now})
                AND ("EmailLockedUntil" IS NULL OR "EmailLockedUntil" <= {now})
                ORDER BY "PublicationId", "UserId" LIMIT 1 FOR UPDATE SKIP LOCKED
                """).ToListAsync(token)).SingleOrDefault()
            : await context.CampaignBroadcastRecipients.Where(row => row.EmailCompletedAt == null &&
                (row.EmailNextAttemptAt == null || row.EmailNextAttemptAt <= now) && (row.EmailLockedUntil == null || row.EmailLockedUntil <= now))
                .OrderBy(row => row.PublicationId).ThenBy(row => row.UserId).FirstOrDefaultAsync(token);
        if (row is null) return null;
        row.EmailAttempts++;
        row.EmailLeaseId = Guid.NewGuid();
        row.EmailLockedUntil = now.AddMinutes(5);
        try { await context.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { context.ChangeTracker.Clear(); return null; }
        if (transaction is not null) await transaction.CommitAsync(token);
        context.ChangeTracker.Clear();
        return row;
    }

    /// <summary>Müştəri aktivliyini, kanal imtinasını və hazırkı yayımı yoxlayır; təhlükəsizlik məktublarına toxunmur.</summary>
    private Task<bool> CanEmailAsync(int publicationId, int userId, CancellationToken token)
        => context.Users.Where(UserProfileAccessPolicy.PersonalAccounts).AnyAsync(user => user.Id == userId &&
            !context.CampaignEmailPreferences.Any(preference => preference.UserId == userId && !preference.EmailEnabled) &&
            CurrentPublications(context).Any(publication => publication.Id == publicationId), token);

    /// <summary>Yalnız öz lease-i üçün son nəticəni yazır; SMTP qəbulunu DB-dəki çatdırılma qeydindən ayırır.</summary>
    private async Task FinishEmailAsync(CampaignBroadcastRecipient claim, bool sent, string? reason, CancellationToken token)
    {
        var row = await OwnedLeaseAsync(claim, token);
        if (row is null) return;
        row.EmailCompletedAt = clock.GetUtcNow().UtcDateTime;
        row.EmailSentAt = sent ? row.EmailCompletedAt : null;
        row.EmailErrorCode = reason;
        row.EmailLockedUntil = null;
        row.EmailLeaseId = null;
        try { await context.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { context.ChangeTracker.Clear(); }
    }

    /// <summary>Beş cəhdə qədər artan fasilə qoyur; qeyri-müəyyən SMTP nəticəsi üçün exactly-once vədi vermir.</summary>
    private async Task RetryEmailAsync(CampaignBroadcastRecipient claim, CancellationToken token)
    {
        var row = await OwnedLeaseAsync(claim, token);
        if (row is null) return;
        var now = clock.GetUtcNow().UtcDateTime;
        row.EmailErrorCode = "DeliveryFailed";
        row.EmailCompletedAt = row.EmailAttempts >= 5 ? now : null;
        row.EmailNextAttemptAt = now.AddSeconds(30 * Math.Pow(2, Math.Min(row.EmailAttempts - 1, 5)));
        row.EmailLockedUntil = null;
        row.EmailLeaseId = null;
        try { await context.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { context.ChangeTracker.Clear(); }
    }

    /// <summary>Başqa worker-in yenilədiyi lease nəticəsini köhnə prosesin əvəz etməsinə icazə vermir.</summary>
    private async Task<CampaignBroadcastRecipient?> OwnedLeaseAsync(CampaignBroadcastRecipient claim, CancellationToken token)
    {
        context.ChangeTracker.Clear();
        return await context.CampaignBroadcastRecipients.SingleOrDefaultAsync(row => row.PublicationId == claim.PublicationId &&
            row.UserId == claim.UserId && row.EmailLeaseId == claim.EmailLeaseId && row.EmailCompletedAt == null, token);
    }
}
