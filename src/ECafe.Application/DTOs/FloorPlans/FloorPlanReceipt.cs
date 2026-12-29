namespace ECafe.Application.DTOs.FloorPlans;

public sealed record FloorPlanReceipt(Guid RequestId, int RestaurantId, int Version, bool Enabled, bool HasPlan);
