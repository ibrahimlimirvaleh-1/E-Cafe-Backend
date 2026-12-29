using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.FloorPlans;

public sealed record FloorPlanPoint([property: JsonRequired] int TableId, [property: JsonRequired] decimal X,
    [property: JsonRequired] decimal Y);
