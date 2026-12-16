using System.Text.Json;
using ECafe.Application.Features.MobileApp;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services.Campaigns;

public sealed partial class CampaignBroadcastProcessor(ECafeDbContext context, IMobilePushOutboxWriter push,
    CampaignEmailComposer composer, ECafe.Application.Services.IEmailService email, TimeProvider clock)
{
    public const string RelatedEntityType = "CampaignPublication";

    public async Task<int> ExpandAsync(int batchSize, CancellationToken token)
    {
        batchSize = Math.Clamp(batchSize, 1, 100);
        await using var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null;
        var publication = context.Database.IsNpgsql()
            ? (await context.CampaignPublications.FromSqlRaw("""
                SELECT * FROM notification.campaign_publications WHERE "CompletedAt" IS NULL
                ORDER BY "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
                """).ToListAsync(token)).SingleOrDefault()
            : await context.CampaignPublications.Where(row => row.CompletedAt == null).OrderBy(row => row.Id).FirstOrDefaultAsync(token);
        if (publication is null) return 0;
        var now = clock.GetUtcNow().UtcDateTime;
        var visible = await CurrentPublications(context).AnyAsync(row => row.Id == publication.Id, token);
        if (!visible)
        {
            publication.CompletedAt = now;
            await context.SaveChangesAsync(token);
            if (transaction is not null) await transaction.CommitAsync(token);
            return 0;
        }
        var restaurantId = await context.RestaurantCampaigns.Where(row => row.Id == publication.CampaignId).Select(row => row.RestaurantId).SingleAsync(token);
        var users = await context.Users.AsNoTracking().Where(UserProfileAccessPolicy.PersonalAccounts)
            .Where(row => row.Id > publication.CursorUserId && row.Id <= publication.AudienceMaxUserId &&
                (row.LoginAttempts.Any(attempt => attempt.IsSuccessful && attempt.AttemptedAt <= publication.PublishedAt) ||
                 row.RefreshTokens.Any(session => session.SessionId != "" && session.CreatedAt <= publication.PublishedAt)))
            .OrderBy(row => row.Id).Take(batchSize).Select(row => new { row.Id, row.PreferredLanguage }).ToListAsync(token);
        var snapshot = JsonSerializer.Deserialize<CampaignPublicationSnapshot>(publication.SnapshotJson)
            ?? throw new InvalidOperationException("Invalid campaign publication snapshot.");
        foreach (var user in users)
        {
            var language = TranslationPolicy.NormalizeLanguage(user.PreferredLanguage);
            var text = snapshot.Localize(language);
            var notification = new Notification
            {
                UserId = user.Id, RestaurantId = restaurantId, TypeId = (int)NotificationType.RestaurantCampaignPublished,
                ChannelId = (int)NotificationChannel.InApp, StatusId = (int)NotificationStatus.Unread,
                Title = text.Title, Message = text.Body, Language = language, CreatedAt = now,
                RelatedEntityType = RelatedEntityType, RelatedEntityId = publication.Id,
                PayloadJson = JsonSerializer.Serialize(new { restaurantId, campaignId = publication.CampaignId, publicationId = publication.Id })
            };
            context.CampaignBroadcastRecipients.Add(new CampaignBroadcastRecipient
            {
                PublicationId = publication.Id, UserId = user.Id, Notification = notification, Language = language
            });
            push.Enqueue(notification);
        }
        if (users.Count > 0) publication.CursorUserId = users[^1].Id;
        if (users.Count < batchSize || publication.CursorUserId >= publication.AudienceMaxUserId) publication.CompletedAt = now;
        // Inbox sətirləri istehsaldakı RealtimeOutboxInterceptor ilə eyni transaction-da SignalR siqnalı yaradır.
        await context.SaveChangesAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
        context.ChangeTracker.Clear();
        return users.Count;
    }

    /// <summary>Yalnız indiki yayım epoxası və ictimai profil şərtlərini keçən kampaniyaları seçir; köhnə yayım növbəsi yenidən canlanmır.</summary>
    internal static IQueryable<CampaignPublication> CurrentPublications(ECafeDbContext db)
    {
        var active = StatusIds.Contract(ContractStatus.Active);
        return db.CampaignPublications.Where(row => row.Campaign.IsPublished && row.Campaign.PublicationVersion == row.CampaignVersion &&
            row.Campaign.Restaurant.IsActive && row.Campaign.Restaurant.Contracts.Any(contract => contract.StatusId == active));
    }
}
