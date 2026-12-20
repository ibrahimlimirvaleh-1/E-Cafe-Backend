using System.Globalization;
using ECafe.Application.DTOs.Feedback;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;

namespace ECafe.Application.Services.Feedback;

public sealed class CustomerFeedbackAudiencePolicy : IFeedbackAudienceAccessPolicy
{
    /// <summary>Müştərinin öz hesabına aid auditoriyanı seçir; restoran və staff səlahiyyəti vermir.</summary>
    public bool Supports(string audience) => audience == CustomerFeedbackPolicy.Customer;

    /// <summary>Canlı hesab/sessiya yoxlamasından sonra yalnız faktiki Customer rolunu və boş restoran kontekstini qəbul edir.</summary>
    public Task<bool> IsAllowedAsync(FeedbackScope scope, FeedbackActorContext actor, CancellationToken token)
        => Task.FromResult(Supports(scope.Audience) && scope.RestaurantId == null && actor.GlobalRole == (int)RoleCode.Customer &&
            (actor.SelectedRole.Length == 0 || actor.SelectedRole == ((int)RoleCode.Customer).ToString(CultureInfo.InvariantCulture)) &&
            actor.SelectedRestaurant.Length == 0);
}
