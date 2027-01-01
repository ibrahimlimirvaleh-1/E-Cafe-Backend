using System.Linq.Expressions;
using ECafe.Domain.Entities;

namespace ECafe.Domain.Policies;

public static class RestaurantContractEndPolicy
{
    /// <summary>Qiymətli müddətdə bitmə anını istisna edir, köhnə müqavilənin sərhədini saxlayır.</summary>
    public static Expression<Func<RestaurantContract, bool>> NotEndedAt(DateTime nowUtc)
        => contract => contract.EndDate == null || contract.EndDate > nowUtc ||
            (contract.PackageFee == null && contract.EndDate == nowUtc);

    /// <summary>Worker-in bitmə emalına düşən müqavilələri eyni UTC sərhədində seçir.</summary>
    public static Expression<Func<RestaurantContract, bool>> EndedAt(DateTime nowUtc)
        => contract => contract.EndDate < nowUtc ||
            (contract.PackageFee != null && contract.EndDate == nowUtc);

    /// <summary>Bitmə şərtini restoran kilidi altında oxunmuş son müqavilə vəziyyətinə tətbiq edir.</summary>
    public static bool HasEnded(RestaurantContract contract, DateTime nowUtc)
        => contract.EndDate < nowUtc || (contract.PackageFee != null && contract.EndDate == nowUtc);
}
