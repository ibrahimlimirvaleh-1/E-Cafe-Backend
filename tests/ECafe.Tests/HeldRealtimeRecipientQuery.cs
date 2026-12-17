using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ECafe.Tests;

internal sealed class HeldRealtimeRecipientQuery : DbCommandInterceptor
{
    private int entered;
    internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Yalnız ilk auditoriya oxumasında cancellation təsdiqini gecikdirir; EF əməliyyatı bitmədən eyni context-in istifadəsini üzə çıxarır.</summary>
    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("auth.users", StringComparison.Ordinal) && Interlocked.CompareExchange(ref entered, 1, 0) == 0)
        {
            Entered.TrySetResult();
            await Release.Task;
        }
        return result;
    }
}
