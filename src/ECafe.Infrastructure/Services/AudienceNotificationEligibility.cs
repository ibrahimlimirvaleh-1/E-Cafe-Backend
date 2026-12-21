using ECafe.Application.Services.Notification;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services;

internal static class AudienceNotificationEligibility
{
    /// <summary>Yalniz aktiv qlobal admin ve canli support icazesi token qeydiyyati/gonderis ucun kecerlidir.</summary>
    public static IQueryable<User> SupportAdministrators(ECafeDbContext context)
        => context.Users.Where(user => user.IsActive && user.RoleId == (int)RoleCode.SuperAdmin &&
            context.RolePermissions.Any(permission => permission.RoleId == (int)RoleCode.SuperAdmin &&
                permission.PermissionId == (int)PermissionCode.ManagePlatformFeedback && !permission.Permission.IsDeleted));

    /// <summary>Public profilin cari aktivlik ve muqavile sertlerini eyni query-de saxlayir.</summary>
    public static IQueryable<RestaurantDiscovery> VisibleDiscoveries(ECafeDbContext context)
    {
        var active = StatusIds.Contract(ContractStatus.Active);
        return context.RestaurantDiscoveries.Where(row => context.Restaurants.Any(restaurant =>
            restaurant.Id == row.RestaurantId && restaurant.IsActive && restaurant.Contracts.Any(contract => contract.StatusId == active)));
    }

    /// <summary>Global support push-unu yalniz heqiqi support movzusu ve serverde yazilmis admin alicisi ile baglayir.</summary>
    public static Task<bool> CanReceiveSupportAsync(ECafeDbContext context, int userId, long? threadId, CancellationToken token)
        => threadId is not > 0 or > int.MaxValue ? Task.FromResult(false) :
            SupportAdministrators(context).AnyAsync(user => user.Id == userId &&
                context.FeedbackThreads.Any(thread => thread.Id == threadId && thread.Destination == CustomerFeedbackPolicy.Support) &&
                context.Notifications.Any(notification => notification.UserId == userId &&
                    notification.TypeId == (int)NotificationType.FeedbackUpdated && notification.RestaurantId == null &&
                    notification.RelatedEntityType == "FeedbackThread" && notification.RelatedEntityId == threadId), token);

    /// <summary>Restoran elani alicisinin heqiqi inbox qeydini ve cari musteri/public aidiyyetini yeniden yoxlayir.</summary>
    public static Task<bool> CanReceiveDiscoveryAsync(ECafeDbContext context, int userId, int? restaurantId, CancellationToken token)
        => restaurantId is not > 0 ? Task.FromResult(false) : context.Users.Where(UserProfileAccessPolicy.PersonalAccounts)
            .AnyAsync(user => user.Id == userId && VisibleDiscoveries(context).Any(row => row.RestaurantId == restaurantId) &&
                context.Notifications.Any(notification => notification.UserId == userId &&
                    notification.TypeId == (int)NotificationType.RestaurantDiscovered &&
                    notification.RelatedEntityType == AudienceNotificationKinds.RestaurantDiscovery &&
                    notification.RelatedEntityId == restaurantId && notification.RestaurantId == restaurantId), token);
}
