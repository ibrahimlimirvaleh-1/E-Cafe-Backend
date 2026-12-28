using ECafe.Application.Services.VisitReviews;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories;

public sealed class VisitFeedbackWriteLock(ECafeDbContext context) : IVisitFeedbackWriteLock
{
    private const int NamespaceKey = -0x564652;

    /// <summary>Yeni rəyləri restorana görə ardıcıllaşdırır; rezervasiya və #146 kilidlərini tutmur.</summary>
    public Task AcquireAsync(int restaurantId, CancellationToken token)
        => context.Database.IsRelational()
            ? context.TransactionLocks.LockAdvisoryAsync(NamespaceKey, restaurantId, token)
            : Task.CompletedTask;
}
