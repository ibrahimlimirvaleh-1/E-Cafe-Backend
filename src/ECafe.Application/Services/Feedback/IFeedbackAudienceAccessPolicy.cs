using ECafe.Application.DTOs.Feedback;

namespace ECafe.Application.Services.Feedback;

public interface IFeedbackAudienceAccessPolicy
{
    bool Supports(string audience);
    Task<bool> IsAllowedAsync(FeedbackScope scope, FeedbackActorContext actor, CancellationToken token);
}
