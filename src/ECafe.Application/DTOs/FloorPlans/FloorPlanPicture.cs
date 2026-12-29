namespace ECafe.Application.DTOs.FloorPlans;

public sealed record FloorPlanPicture(string ImageUrl, int Width, int Height, IReadOnlyList<FloorPlanPublicPoint> Points);
