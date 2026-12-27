using Microsoft.AspNetCore.SignalR;

namespace ECafe.Api.Realtime.Connections;

/// <summary>Serverin tətbiq etdiyi bağlantı limitini infrastruktur xətasından ayırır.</summary>
public sealed class ExpectedRealtimeConnectionLimitException(string message) : HubException(message);
