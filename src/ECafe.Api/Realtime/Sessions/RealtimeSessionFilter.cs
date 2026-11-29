using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.SignalR;

namespace ECafe.Api.Realtime.Sessions;

public sealed class RealtimeSessionFilter(RealtimeSessionRegistry sessions, IErrorMessageProvider messages) : IHubFilter
{
    /// <summary>Hub-a qoşulan sessiyanı cari bazadan yoxlayır; limit filterinin rezerv təmizliyini və hadisə müqavilələrini saxlayır.</summary>
    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        try
        {
            if (!await sessions.RegisterAsync(context.Context))
            {
                context.Context.Abort();
                throw new HubException(messages.GetMessage(ErrorCode.SessionInvalid));
            }
            await next(context);
        }
        catch { sessions.Remove(context.Context.ConnectionId); throw; }
    }

    /// <summary>Hər ayrılmada sessiya qeydini silir; adi SignalR disconnect zəncirini davam etdirir.</summary>
    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
    {
        sessions.Remove(context.Context.ConnectionId);
        await next(context, exception);
    }

    /// <summary>Client metodu çağırışı canlı icazə yoxlamasını keçmədən növbəti handler-ə çatmır.</summary>
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        if (!await sessions.ValidateAsync(context.Context.ConnectionId, context.Context.ConnectionAborted))
            throw new HubException(messages.GetMessage(ErrorCode.SessionInvalid));
        return await next(context);
    }
}
