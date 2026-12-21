using ECafe.Domain.Entities;

namespace ECafe.Application.Services.Notification.Abstract;

public interface IAudienceNotificationWriter
{
    void AddSupportRequest(ECafe.Domain.Entities.Notification notification);
    void AddRestaurantDiscovery(ECafe.Domain.Entities.Notification notification);
}
