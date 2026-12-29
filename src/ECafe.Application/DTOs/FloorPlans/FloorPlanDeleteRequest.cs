using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.FloorPlans;

public sealed record FloorPlanDeleteRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion);
