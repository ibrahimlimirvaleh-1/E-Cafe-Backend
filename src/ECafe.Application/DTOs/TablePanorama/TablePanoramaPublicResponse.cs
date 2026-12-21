namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaPublicResponse(int RestaurantId, IReadOnlyList<TablePanoramaPublicItem> Items);
