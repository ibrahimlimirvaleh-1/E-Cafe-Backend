using System.Text.Json;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Notification;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services;

public sealed class RestaurantDiscoveryProcessor(ECafeDbContext context, IAudienceNotificationWriter writer,
    ITranslationService translations, TimeProvider clock)
{
    /// <summary>Bir ilk elanin alicilarini qisa kilidli batch-de inbox ve kanal novbelerine atomik yazir; restart eyni kursordan davam edir.</summary>
    public async Task<int> ExpandAsync(int batchSize, CancellationToken token)
    {
        batchSize = Math.Clamp(batchSize, 1, 100);
        await using var transaction = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(token) : null;
        var row = context.Database.IsNpgsql()
            ? (await context.RestaurantDiscoveries.FromSqlRaw("""
                SELECT d.* FROM notification.restaurant_discoveries d
                WHERE d."CompletedAt" IS NULL AND EXISTS (
                    SELECT 1 FROM core.restaurants r WHERE r.id = d."RestaurantId" AND r.is_active AND NOT r."IsDeleted"
                    AND EXISTS (SELECT 1 FROM core.restaurant_contracts c WHERE c.restaurant_id = r.id AND c.status_id = 6003 AND NOT c."IsDeleted"))
                ORDER BY d."RestaurantId" LIMIT 1 FOR UPDATE OF d SKIP LOCKED
                """).ToListAsync(token)).SingleOrDefault()
            : await AudienceNotificationEligibility.VisibleDiscoveries(context).Where(value => value.CompletedAt == null)
                .OrderBy(value => value.RestaurantId).FirstOrDefaultAsync(token);
        if (row is null) return 0;
        var users = await context.Users.AsNoTracking().Where(UserProfileAccessPolicy.PersonalAccounts)
            .Where(user => user.Id > row.CursorUserId && user.Id <= row.AudienceMaxUserId && user.CreatedAt <= row.PublishedAt)
            .OrderBy(user => user.Id).Take(batchSize).Select(user => new { user.Id, user.PreferredLanguage }).ToListAsync(token);
        var snapshot = await translations.GetPublishedAsync(token);
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var user in users)
        {
            var language = TranslationPolicy.NormalizeLanguage(user.PreferredLanguage);
            var messages = snapshot.ForLanguage(language).Messages;
            var notification = new Notification
            {
                UserId = user.Id, RestaurantId = row.RestaurantId, TypeId = (int)NotificationType.RestaurantDiscovered,
                ChannelId = (int)NotificationChannel.InApp, StatusId = (int)NotificationStatus.Unread,
                Title = LimitTitle(messages.GetValueOrDefault(AudienceNotificationKinds.DiscoveryTitleKey, "Yeni restoran")),
                Message = FormatMessage(messages.GetValueOrDefault(AudienceNotificationKinds.DiscoveryMessageKey,
                    "{{restaurant}} indi ECafe-da."), row.RestaurantName),
                TitleKey = AudienceNotificationKinds.DiscoveryTitleKey, MessageKey = AudienceNotificationKinds.DiscoveryMessageKey,
                TranslationArgumentsJson = JsonSerializer.Serialize(new ECafe.Application.Services.Localization.Concrete.NotificationTextService.Arguments(
                    null, new Dictionary<string, object?> { ["restaurant"] = row.RestaurantName })),
                Language = language, TranslationVersion = snapshot.Version, CreatedAt = now,
                RelatedEntityType = AudienceNotificationKinds.RestaurantDiscovery, RelatedEntityId = row.RestaurantId,
                PayloadJson = JsonSerializer.Serialize(new { restaurantId = row.RestaurantId })
            };
            context.Notifications.Add(notification);
            writer.AddRestaurantDiscovery(notification);
        }
        if (users.Count > 0) row.CursorUserId = users[^1].Id;
        if (users.Count < batchSize || row.CursorUserId >= row.AudienceMaxUserId) row.CompletedAt = now;
        await context.SaveChangesAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
        context.ChangeTracker.Clear();
        return users.Count;
    }

    /// <summary>Yalniz teyin olunmus placeholder-i acir ve notification sutununun movcud olcusunu qoruyur.</summary>
    private static string FormatMessage(string template, string restaurant)
    {
        var value = template.Replace("{{restaurant}}", restaurant, StringComparison.Ordinal);
        return value.Length <= 1000 ? value : value[..997] + "...";
    }

    /// <summary>Yayimlanmis basliq DB-nin movcud olcusunden boyuk olsa da fanout novbesini saxlamir.</summary>
    private static string LimitTitle(string value) => value.Length <= 200 ? value : value[..197] + "...";
}
