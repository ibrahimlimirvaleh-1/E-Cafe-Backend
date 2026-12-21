using System.Text.Json;
using ECafe.Application.Common.Outbox;
using ECafe.Application.Features.MobileApp;
using ECafe.Application.Services.Notification;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using Microsoft.Extensions.Configuration;

namespace ECafe.Infrastructure.Services;

public sealed class AudienceNotificationWriter(ECafeDbContext context, IMobilePushOutboxWriter push,
    IConfiguration configuration, TimeProvider clock) : IAudienceNotificationWriter
{
    /// <summary>Yalniz yeni support muracietinin generic email ve global push niyyetini eyni transaction-a elave edir.</summary>
    public void AddSupportRequest(Notification notification)
    {
        AddEmail(notification, AudienceNotificationKinds.SupportRequest);
        if (!configuration.GetValue<bool>("MobileApp:PushDeliveryReady") ||
            !Guid.TryParse(configuration["MobileApp:ExpoProjectId"], out _)) return;
        context.OutboxEvents.Add(new OutboxEvent
        {
            Id = Guid.NewGuid(), EventType = OutboxEventTypes.MobilePushRequested,
            AggregateType = AudienceNotificationKinds.SupportRequest, AggregateId = notification.RelatedEntityId ?? 0,
            Payload = JsonSerializer.Serialize(new MobilePushOutboxPayload(notification.UserId, null,
                AudienceNotificationKinds.SupportRequest, notification.RelatedEntityId)),
            OccurredAt = clock.GetUtcNow().UtcDateTime
        });
    }

    /// <summary>Yeni restoranin inbox, email ve push yaradilisini bir fanout transaction-inda birlesdirir.</summary>
    public void AddRestaurantDiscovery(Notification notification)
    {
        AddEmail(notification, AudienceNotificationKinds.RestaurantDiscovery);
        push.Enqueue(notification);
    }

    /// <summary>Notification FK-si ile bir email niyyeti yaradir; provider burada cagirilmir.</summary>
    private void AddEmail(Notification notification, string kind)
        => context.AudienceEmailDeliveries.Add(new AudienceEmailDelivery
        {
            Notification = notification, Kind = kind, CreatedAt = clock.GetUtcNow().UtcDateTime
        });
}
