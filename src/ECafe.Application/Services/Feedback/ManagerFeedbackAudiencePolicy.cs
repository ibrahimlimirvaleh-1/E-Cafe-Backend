using System.Globalization;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed class ManagerFeedbackAudiencePolicy(IUserRestaurantRepository assignments, IBaseRepository<RolePermission> permissions)
    : IFeedbackAudienceAccessPolicy
{
    /// <summary>Yalnız restoranın menecer inbox-u üçün strategiyanı seçir.</summary>
    public bool Supports(string audience) => audience == CustomerFeedbackPolicy.Manager;

    /// <summary>Global admin əvəzlənməsini rədd edir; cari Manager profili, canlı təyinat və permission hər çağırışda DB-dən yoxlanır.</summary>
    public async Task<bool> IsAllowedAsync(FeedbackScope scope, FeedbackActorContext actor, CancellationToken token)
    {
        if (!Supports(scope.Audience) || actor.GlobalRole == (int)RoleCode.SuperAdmin || scope.RestaurantId is not > 0 ||
            actor.SelectedRole != ((int)RoleCode.Manager).ToString(CultureInfo.InvariantCulture) ||
            actor.SelectedRestaurant != scope.RestaurantId.Value.ToString(CultureInfo.InvariantCulture)) return false;
        if (await assignments.GetActiveRoleIdAsync(actor.UserId, scope.RestaurantId.Value) != (int)RoleCode.Manager) return false;
        return await permissions.Query(row => row.RoleId == (int)RoleCode.Manager &&
            row.PermissionId == (int)PermissionCode.ManageCustomerFeedback && !row.Permission.IsDeleted).AnyAsync(token);
    }
}
