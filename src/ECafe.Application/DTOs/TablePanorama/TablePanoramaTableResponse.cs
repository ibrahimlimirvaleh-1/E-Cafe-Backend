namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaTableResponse(int TableId, int TableNo, string? Name, bool IsActive, int Version, bool HasPanorama, string? ImageUrl, int? Width, int? Height);
