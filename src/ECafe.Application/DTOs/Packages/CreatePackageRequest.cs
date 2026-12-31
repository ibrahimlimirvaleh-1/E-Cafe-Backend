namespace ECafe.Application.DTOs.Packages;

public sealed record CreatePackageRequest(string? Name, string? InternalDescription, string[]? Modules, bool IsComingSoon,
    decimal? MonthlyPrice = null);
