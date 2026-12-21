namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaContextResponse(int RestaurantId, string RestaurantName, bool Enabled, int SettingVersion, bool CanManage, TablePanoramaUploadPolicy? UploadPolicy, IReadOnlyList<TablePanoramaTableResponse> Tables);
