namespace ECafe.Application.DTOs.RestaurantContract;

public sealed record ContractPricingRequest(int PackageVersionId, DateTime StartDate, DateTime EndDate,
    bool PanoramaAgreed, decimal? PanoramaCaptureFee = null, int? ContractId = null);
