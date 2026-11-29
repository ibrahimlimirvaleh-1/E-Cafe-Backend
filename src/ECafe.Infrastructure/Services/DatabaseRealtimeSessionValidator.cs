using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Services;

public sealed class DatabaseRealtimeSessionValidator(ECafeDbContext context) : IRealtimeSessionValidator
{
    /// <summary>Bütün təhlükəsizlik şərtlərini eyni SQL sorğusunda yoxlayır; Redis və köhnə tracking vəziyyətindən istifadə etmir.</summary>
    public Task<bool> IsActiveAsync(int userId, int sessionVersion, string sessionId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return context.Users.AsNoTracking().AnyAsync(user => user.Id == userId && !user.IsDeleted && user.IsActive &&
            user.SessionVersion == sessionVersion &&
            (!UserProfileAccessPolicy.RestaurantRoleIds.Contains(user.RoleId) ||
             user.UserRestaurants.Any(assignment => assignment.IsActive && !assignment.IsDeleted &&
                 UserProfileAccessPolicy.RestaurantRoleIds.Contains(assignment.RoleId))) &&
            context.UserRefreshTokens.Any(token => token.UserId == userId && !token.IsDeleted &&
                token.SessionId == sessionId && token.RevokedAt == null && token.ExpiresAt > now), cancellationToken);
    }
}
