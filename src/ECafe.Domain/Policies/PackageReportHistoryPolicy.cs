using System.Linq.Expressions;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;

namespace ECafe.Domain.Policies;

public static class PackageReportHistoryPolicy
{
    /// <summary>Faktiki qüvvəyə minmiş hesabat paketlərini və əvvəlki paketsiz müqavilə hüququnu seçir.</summary>
    public static Expression<Func<RestaurantContract, bool>> GrantsReports()
    {
        var active = StatusIds.Contract(ContractStatus.Active);
        var expired = StatusIds.Contract(ContractStatus.Expired);
        return value => value.PackageVersionId == null &&
                (value.StatusId == active || value.StatusId == expired || value.SupersededAt != null) ||
            value.PackageActivatedAt != null && value.PackageVersion != null &&
                (value.PackageVersion.Modules & PackageModule.Reports) == PackageModule.Reports;
    }
}
