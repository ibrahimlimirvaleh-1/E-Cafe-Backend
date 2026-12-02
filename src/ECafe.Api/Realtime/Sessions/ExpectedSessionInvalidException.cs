using Microsoft.AspNetCore.SignalR;

namespace ECafe.Api.Realtime.Sessions;

/// <summary>Yalniz gozlenilen sessiya reddini isareleyir; client ucun evvelki HubException mesaji saxlanir.</summary>
public sealed class ExpectedSessionInvalidException(string message) : HubException(message);
