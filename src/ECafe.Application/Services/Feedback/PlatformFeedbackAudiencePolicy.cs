using System.Globalization;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Repository;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed class PlatformFeedbackAudiencePolicy(IBaseRepository<RolePermission> permissions) : IFeedbackAudienceAccessPolicy
{
    /// <summary>Support yazışması və yalnız oxunan restoran oversight-u üçün platforma auditoriyasını seçir.</summary>
    public bool Supports(string audience) => audience is CustomerFeedbackPolicy.Support or CustomerFeedbackPolicy.Oversight;

    /// <summary>Yalnız faktiki platforma adminini və canlı permission-u qəbul edir; support-a restoran konteksti vermir.</summary>
    public async Task<bool> IsAllowedAsync(FeedbackScope scope, FeedbackActorContext actor, CancellationToken token)
    {
        if (!Supports(scope.Audience) || actor.GlobalRole != (int)RoleCode.SuperAdmin ||
            actor.SelectedRole.Length > 0 && actor.SelectedRole != ((int)RoleCode.SuperAdmin).ToString(CultureInfo.InvariantCulture) ||
            scope.RestaurantId is <= 0 || scope.Audience == CustomerFeedbackPolicy.Support && scope.RestaurantId != null ||
            actor.SelectedRestaurant.Length > 0 && (!int.TryParse(actor.SelectedRestaurant, out var id) || id <= 0)) return false;
        return await permissions.Query(row => row.RoleId == (int)RoleCode.SuperAdmin &&
            row.PermissionId == (int)PermissionCode.ManagePlatformFeedback && !row.Permission.IsDeleted).AnyAsync(token);
    }
}
