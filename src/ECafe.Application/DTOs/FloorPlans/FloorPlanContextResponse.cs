namespace ECafe.Application.DTOs.FloorPlans;

public sealed record FloorPlanContextResponse(int RestaurantId, bool Enabled, int Version, bool HasPlan, bool CanManage, FloorPlanPicture? Plan);
