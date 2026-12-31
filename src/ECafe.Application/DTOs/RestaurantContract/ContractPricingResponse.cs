namespace ECafe.Application.DTOs.RestaurantContract;

public sealed record ContractPricingResponse(decimal MonthlyPrice, decimal PackageFee, decimal PanoramaCaptureFee, decimal Total);
