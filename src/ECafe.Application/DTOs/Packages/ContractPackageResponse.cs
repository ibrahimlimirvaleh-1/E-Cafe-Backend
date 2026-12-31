namespace ECafe.Application.DTOs.Packages;

public sealed record ContractPackageResponse(int Id, int VersionId, int Version, string Name, string[] Modules, decimal? MonthlyPrice = null);
