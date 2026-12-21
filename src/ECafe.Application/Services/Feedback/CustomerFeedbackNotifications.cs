using System.Text.Json;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repository;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed class CustomerFeedbackNotifications(IUserRepository users, IBaseRepository<RolePermission> permissions,
    IBaseRepository<Domain.Entities.Notification> notifications, ITranslationService translations, INotificationChangeDispatcher dispatcher, TimeProvider clock,
    ECafe.Application.Services.Notification.Abstract.IAudienceNotificationWriter audienceWriter)
{
    /// <summary>Qarsi terefe inbox yazir; yalniz ilk support muracietinde admin ucun generic email/push elave edir, oversight yayimi yoxdur.</summary>
    public async Task AddAsync(FeedbackThread thread, FeedbackEntry entry, string kind, CancellationToken token)
    {
        var toCustomer = kind == "resolve" || kind == "message" && entry.AuthorKind != CustomerFeedbackPolicy.Customer;
        var target = toCustomer ? CustomerFeedbackPolicy.Customer : thread.Destination == CustomerFeedbackPolicy.Support
            ? CustomerFeedbackPolicy.Support : CustomerFeedbackPolicy.Manager;
        var query = users.Query(user => user.IsActive);
        if (toCustomer) query = query.Where(user => user.Id == thread.CustomerUserId && user.RoleId == (int)RoleCode.Customer);
        else if (target == CustomerFeedbackPolicy.Support)
        {
            if (!await permissions.Query(row => row.RoleId == 1 && row.PermissionId == (int)PermissionCode.ManagePlatformFeedback &&
                !row.Permission.IsDeleted).AnyAsync(token)) return;
            query = query.Where(user => user.RoleId == (int)RoleCode.SuperAdmin);
        }
        else
        {
            if (!await permissions.Query(row => row.RoleId == 3 && row.PermissionId == (int)PermissionCode.ManageCustomerFeedback &&
                !row.Permission.IsDeleted).AnyAsync(token)) return;
            query = query.Where(user => user.RoleId != (int)RoleCode.SuperAdmin && user.UserRestaurants.Any(assignment =>
                assignment.IsActive && !assignment.IsDeleted && assignment.Restaurant.IsActive && assignment.RoleId == 3 && assignment.RestaurantId == thread.RestaurantId));
        }
        var recipients = await query.Select(user => new { user.Id, user.PreferredLanguage }).ToListAsync(token);
        if (recipients.Count == 0) return;
        var snapshot = await translations.GetPublishedAsync(token);
        foreach (var recipient in recipients)
        {
            var language = TranslationPolicy.NormalizeLanguage(recipient.PreferredLanguage);
            var dictionary = snapshot.ForLanguage(language).Messages;
            var notification = new Domain.Entities.Notification
            {
                UserId = recipient.Id, RestaurantId = target == CustomerFeedbackPolicy.Manager ? thread.RestaurantId : null,
                TypeId = (int)NotificationType.FeedbackUpdated, ChannelId = (int)NotificationChannel.InApp, StatusId = (int)NotificationStatus.Unread,
                Title = Limit(dictionary.GetValueOrDefault(FeedbackNotificationTexts.TitleKey, FeedbackNotificationTexts.Title), 200),
                Message = Limit(dictionary.GetValueOrDefault(FeedbackNotificationTexts.MessageKey, FeedbackNotificationTexts.Message), 1000),
                TitleKey = FeedbackNotificationTexts.TitleKey, MessageKey = FeedbackNotificationTexts.MessageKey,
                TranslationArgumentsJson = "{}", Language = language, TranslationVersion = snapshot.Version,
                RelatedEntityType = FeedbackNotificationTexts.EntityType, RelatedEntityId = thread.Id, CreatedAt = clock.GetUtcNow().UtcDateTime,
                PayloadJson = JsonSerializer.Serialize(new { feedbackTarget = target, threadId = thread.Id,
                    restaurantId = target == CustomerFeedbackPolicy.Manager ? thread.RestaurantId : null })
            };
            await notifications.Add(notification);
            if (kind == "create" && thread.Destination == CustomerFeedbackPolicy.Support && target == CustomerFeedbackPolicy.Support)
                audienceWriter.AddSupportRequest(notification);
            await dispatcher.NotifyChangedAsync(recipient.Id, token);
        }
    }

    /// <summary>Yalnız notification sütununun mövcud ölçüsünü qoruyur; müraciətin saxlanmış mətnini qısaltmır.</summary>
    private static string Limit(string value, int maximum) => value.Length <= maximum ? value : value[..(maximum - 3)] + "...";
}
