namespace ECafe.Application.Services.TablePanoramas;
public interface ITablePanoramaAccess
{
    Task<int> RequireAdminAsync(CancellationToken token);
    Task RequireManagerAsync(int restaurantId, CancellationToken token);
}
