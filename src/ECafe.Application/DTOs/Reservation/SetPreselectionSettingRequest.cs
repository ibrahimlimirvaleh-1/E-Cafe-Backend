using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.Reservation;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetPreselectionSettingRequest(
    [property: JsonRequired] bool Enabled, [property: JsonRequired] long ExpectedVersion);
