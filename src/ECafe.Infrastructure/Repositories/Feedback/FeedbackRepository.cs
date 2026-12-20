using ECafe.Application.Repositories.Feedback;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.Feedback;

public sealed class FeedbackRepository(ECafeDbContext context) : BaseRepository<FeedbackThread>(context), IFeedbackRepository
{
    /// <summary>UUID və auth yazılarını eyni actor üzrə ardıcıllaşdırır; qarşı tərəfin notification FK key-share kilidinə mane olmur.</summary>
    public Task LockActorAsync(int actor, CancellationToken token)
        => Context.Database.IsRelational()
            ? Context.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM auth.users WHERE id = {actor} FOR NO KEY UPDATE", token)
            : Task.CompletedTask;

    /// <summary>Eyni söhbətin cavab/bağlama/reopen yazılarını real transaction-da bir sətrə görə ardıcıllaşdırır.</summary>
    public Task LockAsync(int id, CancellationToken token)
        => Context.Database.IsRelational()
            ? Context.Database.ExecuteSqlInterpolatedAsync($"SELECT \"Id\" FROM feedback.threads WHERE \"Id\" = {id} FOR UPDATE", token)
            : Task.CompletedTask;
}
