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
    /// <summary>Səhifədən asılı olmayan qeydçi və ofisiant seçimlərində hesabat hüququ olmayan tarixi satışları nəzərə almır.</summary>
    public async Task<DashboardFinanceFilterOptions> GetFinanceFilterOptionsAsync(DashboardScope scope, CancellationToken token)
    {
        if (scope.Role is not (RoleCode.Owner or RoleCode.SuperAdmin))
            throw new ForbiddenException(ErrorCode.AccessDenied);
        var ids = Restaurants(scope).Select(row => row.Id);
        var assignedWaiters = db.UserRestaurants.Where(row => ids.Contains(row.RestaurantId) && row.RoleId == (int)RoleCode.Waiter &&
            row.IsActive && row.User.IsActive).Select(row => row.UserId);
        var historical = db.Orders.Where(row => ids.Contains(row.RestaurantId) && row.WaiterUserId != null && row.ServedAt != null);
        if (scope.RestrictReportHistoryToPackage)
        {
            var terms = HistoricalReportTerms();
            historical = historical.Where(row => terms.Any(term => term.RestaurantId == row.RestaurantId &&
                row.ServedAt >= (term.PackageActivatedAt ?? term.StartDate) &&
                (term.EndDate == null || row.ServedAt < term.EndDate) &&
                (term.SupersededAt == null || row.ServedAt < term.SupersededAt) &&
                (term.PackageTerminatedAt == null || row.ServedAt < term.PackageTerminatedAt)));
        }
        var waiterIds = assignedWaiters.Union(historical.Select(row => row.WaiterUserId!.Value));
        var recorderIds = Receipts(scope).Where(row => row.CreatedByUserId != null).Select(row => row.CreatedByUserId!.Value).Distinct();
        var users = db.Users.IgnoreQueryFilters().AsNoTracking();
        var waiters = await users.Where(row => waiterIds.Contains(row.Id)).OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new DashboardActorOption(row.Id, row.IsDeleted ? null : row.Name)).ToListAsync(token);
        var recorders = await users.Where(row => recorderIds.Contains(row.Id)).OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new DashboardActorOption(row.Id, row.IsDeleted ? null : row.Name)).ToListAsync(token);
        return new(DashboardReceiptFilterPolicy.PaymentMethodIds, waiters, recorders);
    }
}
