namespace ECafe.Application.Services.VisitReviews;

public interface IVisitFeedbackWriteLock
{
    Task AcquireAsync(int restaurantId, CancellationToken token);
}
