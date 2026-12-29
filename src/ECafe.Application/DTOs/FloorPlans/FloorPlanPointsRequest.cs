using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.FloorPlans;

public sealed record FloorPlanPointsRequest([property: JsonRequired] Guid RequestId,
    [property: JsonRequired] int ExpectedVersion, [property: JsonRequired] FloorPlanPoint[] Points);
