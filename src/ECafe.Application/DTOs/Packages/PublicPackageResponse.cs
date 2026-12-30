namespace ECafe.Application.DTOs.Packages;

public sealed record PublicPackageResponse(int Id, string Name, PackageVersionResponse CurrentVersion);
