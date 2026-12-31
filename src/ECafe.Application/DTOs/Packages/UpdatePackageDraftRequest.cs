namespace ECafe.Application.DTOs.Packages;

public sealed record UpdatePackageDraftRequest(int ExpectedRevision, string[]? Modules, decimal? MonthlyPrice = null);
