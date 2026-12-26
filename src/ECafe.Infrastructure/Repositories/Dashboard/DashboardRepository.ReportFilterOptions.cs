using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.Dashboard;

public sealed partial class DashboardRepository
{
    /// <summary>Səhifə sətirlərindən asılı olmayan, yalnız səlahiyyətli restoranların real satış ofisiantı və ilkin qeydçi seçimlərini qaytarır.</summary>
    public async Task<DashboardFinanceFilterOptions> GetFinanceFilterOptionsAsync(DashboardScope scope, CancellationToken token)
    {
        if (scope.Role is not (RoleCode.Owner or RoleCode.SuperAdmin))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var ids = Restaurants(scope).Select(row => row.Id);
        var assignedWaiters = db.UserRestaurants.Where(row => ids.Contains(row.RestaurantId) && row.RoleId == (int)RoleCode.Waiter &&
            row.IsActive && row.User.IsActive).Select(row => row.UserId);
        var historicalWaiters = db.Orders.Where(row => ids.Contains(row.RestaurantId) && row.WaiterUserId != null && row.ServedAt != null)
            .Select(row => row.WaiterUserId!.Value);
        var waiterIds = assignedWaiters.Union(historicalWaiters);
        var recorderIds = Receipts(scope).Where(row => row.CreatedByUserId != null).Select(row => row.CreatedByUserId!.Value).Distinct();
        var users = db.Users.IgnoreQueryFilters().AsNoTracking();
        var waiters = await users.Where(row => waiterIds.Contains(row.Id)).OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new DashboardActorOption(row.Id, row.IsDeleted ? null : row.Name)).ToListAsync(token);
        var recorders = await users.Where(row => recorderIds.Contains(row.Id)).OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new DashboardActorOption(row.Id, row.IsDeleted ? null : row.Name)).ToListAsync(token);
        return new(DashboardReceiptFilterPolicy.PaymentMethodIds, waiters, recorders);
    }
}
