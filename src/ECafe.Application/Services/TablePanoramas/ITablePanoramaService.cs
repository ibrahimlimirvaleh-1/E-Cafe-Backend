using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.TablePanorama;

namespace ECafe.Application.Services.TablePanoramas;

public interface ITablePanoramaService
{
    Task<TablePanoramaContextResponse> ContextAsync(int restaurantId, bool manager, CancellationToken token);
    Task<TablePanoramaPublicResponse> PublicAsync(int restaurantId, CancellationToken token);
    Task<GetFileResponse> ImageAsync(int restaurantId, int tableId, int version, string audience, CancellationToken token);
    Task<TablePanoramaReceipt> SettingAsync(int restaurantId, TablePanoramaSettingRequest request, CancellationToken token);
    Task<TablePanoramaReceipt> SaveAsync(int restaurantId, int tableId, TablePanoramaSaveRequest request, CancellationToken token);
    Task<TablePanoramaReceipt> DeleteAsync(int restaurantId, int tableId, TablePanoramaDeleteRequest request, CancellationToken token);
    Task<TablePanoramaReceipt> ByRequestAsync(int restaurantId, Guid requestId, CancellationToken token);
}
