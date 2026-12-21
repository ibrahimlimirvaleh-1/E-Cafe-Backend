using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Application.Common.Audit;
using ECafe.Application.Features.MobileApp;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services;

internal static class MobilePushEligibilityPolicy
{
    private static readonly int[] StaffRoleIds =
        [(int)RoleCode.Owner, (int)RoleCode.Manager, (int)RoleCode.Waiter, (int)RoleCode.Kitchen];

    /// <summary>
    /// Push qeydiyyatı və göndərişi üçün eyni icazəni tətbiq edir: aktiv işçi aidiyyəti,
    /// adminin açdığı restoran mobil modulu və qüvvədə olan müqavilə tələb olunur.
    /// Restoran göstərildikdə başqa restorandakı aidiyyət icazə hesab edilmir.
    /// </summary>
    public static IQueryable<UserRestaurant> EligibleStaff(ECafeDbContext context, int? restaurantId = null)
    {
        var activeContractStatusId = StatusIds.Contract(ContractStatus.Active);
        return context.UserRestaurants.Where(assignment =>
            (!restaurantId.HasValue || assignment.RestaurantId == restaurantId.Value) &&
            assignment.IsActive && assignment.User.IsActive &&
            StaffRoleIds.Contains(assignment.RoleId) &&
            assignment.Restaurant.IsActive && assignment.Restaurant.MobilePushEnabled &&
            assignment.Restaurant.ShowMobileDownloadLink &&
            assignment.Restaurant.Contracts.Any(contract => contract.StatusId == activeContractStatusId));
    }

    /// <summary>Aktiv müştəri və son profili bağlanmış şəxsi hesabları DB-dən seçir; köhnə JWT və işçi push icazəsinə güvənmir.</summary>
    public static IQueryable<User> EligibleCustomers(ECafeDbContext context)
        => context.Users.Where(UserProfileAccessPolicy.PersonalAccounts);

    /// <summary>
    /// Musterinin oz emeliyyati/kampaniya/ilk restoran elani ve ya selahiyyetli adminin support-create aliciligini canli yoxlayir.
    /// Xususi auditoriya novleri isci fallback-ine kecmir; global scope yalniz support-create ucundur.
    /// </summary>
    public static async Task<bool> CanReceiveAsync(ECafeDbContext context,
        MobilePushOutboxPayload payload, CancellationToken cancellationToken)
    {
        if (payload.RelatedEntityType == ECafe.Application.Services.Notification.AudienceNotificationKinds.SupportRequest)
            return payload.RestaurantId == null &&
                await AudienceNotificationEligibility.CanReceiveSupportAsync(context, payload.UserId, payload.RelatedEntityId, cancellationToken);
        if (payload.RelatedEntityType == ECafe.Application.Services.Notification.AudienceNotificationKinds.RestaurantDiscovery)
            return payload.RelatedEntityId == payload.RestaurantId &&
                await AudienceNotificationEligibility.CanReceiveDiscoveryAsync(context, payload.UserId, payload.RestaurantId, cancellationToken);
        if (payload.RestaurantId is not > 0) return false;
        // Kampaniya yayımı şəxsi müştəri auditoriyası üçündür; personal fallback-i alıcı/epoxa yoxlamasını əvəz etmir.
        if (payload.RelatedEntityType == Campaigns.CampaignBroadcastProcessor.RelatedEntityType)
            return await EligibleCustomers(context).AnyAsync(user => user.Id == payload.UserId, cancellationToken) &&
                await OwnsCustomerResourceAsync(context, payload, cancellationToken);

        if (await EligibleCustomers(context).AnyAsync(user => user.Id == payload.UserId, cancellationToken))
            return await OwnsCustomerResourceAsync(context, payload, cancellationToken);

        return await EligibleStaff(context, payload.RestaurantId)
            .AnyAsync(assignment => assignment.UserId == payload.UserId, cancellationToken);
    }

    /// <summary>
    /// Serverin növbəyə yazdığı obyektin həmin müştəri və restorana aidliyini təkrar yoxlayır.
    /// Köhnə, obyekt əlaqəsi olmayan işçi hadisələri müştəri roluna keçid ilə telefon bildirişinə çevrilmir.
    /// </summary>
    private static Task<bool> OwnsCustomerResourceAsync(ECafeDbContext context,
        MobilePushOutboxPayload payload, CancellationToken cancellationToken)
    {
        if (payload.RelatedEntityId is not > 0 or > int.MaxValue)
            return Task.FromResult(false);

        var entityId = (int)payload.RelatedEntityId.Value;
        return payload.RelatedEntityType switch
        {
            Campaigns.CampaignBroadcastProcessor.RelatedEntityType => context.CampaignBroadcastRecipients.AnyAsync(recipient =>
                recipient.PublicationId == entityId && recipient.UserId == payload.UserId &&
                recipient.Publication.Campaign.RestaurantId == payload.RestaurantId &&
                Campaigns.CampaignBroadcastProcessor.CurrentPublications(context).Any(publication => publication.Id == entityId), cancellationToken),
            AuditEntityTypes.Reservation => context.Reservations.AnyAsync(reservation =>
                reservation.Id == entityId && reservation.RestaurantId == payload.RestaurantId &&
                reservation.CustomerUserId == payload.UserId, cancellationToken),
            AuditEntityTypes.ReservationRefund => context.ReservationRefunds.AnyAsync(refund =>
                refund.Id == entityId && refund.Reservation.RestaurantId == payload.RestaurantId &&
                refund.Reservation.CustomerUserId == payload.UserId, cancellationToken),
            AuditEntityTypes.Order => context.Orders.AnyAsync(order =>
                order.Id == entityId && order.RestaurantId == payload.RestaurantId &&
                order.CustomerUserId == payload.UserId, cancellationToken),
            AuditEntityTypes.TableSession => context.TableSessions.AnyAsync(session =>
                session.Id == entityId && session.RestaurantId == payload.RestaurantId &&
                session.CustomerUserId == payload.UserId, cancellationToken),
            _ => Task.FromResult(false)
        };
    }
}
