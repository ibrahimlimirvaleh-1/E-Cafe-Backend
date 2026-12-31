namespace ECafe.Application.DTOs.Packages;

public sealed record AdminPackageResponse(int Id, string Name, string? InternalDescription, int Revision,
    bool IsComingSoon, bool IsArchived, string[] DraftModules, PackageVersionResponse? CurrentVersion,
    IReadOnlyList<PackageVersionResponse>? Versions = null, decimal? DraftMonthlyPrice = null);
