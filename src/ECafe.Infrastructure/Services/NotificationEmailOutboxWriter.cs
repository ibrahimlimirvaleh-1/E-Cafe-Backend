using System.Text.Json;
using ECafe.Application.Common.Outbox;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services;

public sealed class NotificationEmailOutboxWriter(ECafeDbContext context) : INotificationEmailOutboxWriter
{
    /// <summary>Uyğun bildirişi e-poçt növbəsinə yazır; məxfi müraciət yalnız saytdaxili, mətbəx statusları isə mövcud kanallarda qalır.</summary>
    public async Task EnqueueAsync(Notification notification)
    {
        if (notification.ChannelId != (int)NotificationChannel.InApp ||
            notification.TypeId == (int)NotificationType.FeedbackUpdated ||
            (NotificationType)notification.TypeId is NotificationType.CustomerOrderAccepted
                or NotificationType.CustomerOrderPreparing or NotificationType.CustomerOrderReady
                or NotificationType.WaiterOrderAccepted or NotificationType.WaiterOrderPreparing)
            return;

        var recipient = await context.Users.AsNoTracking()
            .Where(user => user.Id == notification.UserId && user.IsActive)
            .Select(user => new { user.Email, user.Name })
            .SingleOrDefaultAsync();

        if (recipient is null || string.IsNullOrWhiteSpace(recipient.Email))
            return;

        var aggregateType = notification.RelatedEntityType ?? "Notification";
        var aggregateId = notification.RelatedEntityId ?? notification.UserId;
        context.OutboxEvents.Add(new OutboxEvent
        {
            Id = Guid.NewGuid(),
            EventType = OutboxEventTypes.EmailNotificationRequested,
            AggregateType = aggregateType,
            AggregateId = aggregateId,
            Payload = JsonSerializer.Serialize(new EmailNotificationOutboxPayload
            {
                ToEmail = recipient.Email.Trim(),
                ToName = recipient.Name,
                Subject = notification.Title,
                Body = notification.Message,
                Language = notification.TitleKey != null || notification.MessageKey != null ? notification.Language : null,
                RelatedEntityType = notification.RelatedEntityType,
                RelatedEntityId = notification.RelatedEntityId
            }),
            OccurredAt = DateTime.UtcNow
        });
    }
}
