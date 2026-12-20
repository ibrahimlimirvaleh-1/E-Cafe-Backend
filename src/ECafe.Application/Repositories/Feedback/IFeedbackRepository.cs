using ECafe.Application.Repository;
using ECafe.Domain.Entities;

namespace ECafe.Application.Repositories.Feedback;

public interface IFeedbackRepository : IBaseRepository<FeedbackThread>
{
    Task LockActorAsync(int actor, CancellationToken token);
    Task LockAsync(int id, CancellationToken token);
}
