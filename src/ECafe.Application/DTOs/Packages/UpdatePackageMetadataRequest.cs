namespace ECafe.Application.DTOs.Packages;

public sealed record UpdatePackageMetadataRequest(int ExpectedRevision, string? Name, string? InternalDescription);
