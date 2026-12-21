namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaReceipt(Guid RequestId, string Kind, int RestaurantId, int? TableId, int Version, bool? Enabled, bool? HasPanorama);
