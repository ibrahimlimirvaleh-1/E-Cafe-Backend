namespace ECafe.Application.DTOs.Packages;

public sealed record PackageVersionResponse(int Id, int Version, string[] Modules, DateTime PublishedAt, decimal? MonthlyPrice = null);
