using ECafe.Application.DTOs.Order;
using ECafe.Application.Common.Pagination;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Services.Orders;
using ECafe.Domain.Enums;
using ECafe.Domain.Services;
using ECafe.Infrastructure.Context;
using ECafe.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using OrderEntity = ECafe.Domain.Entities.Order;

namespace ECafe.Infrastructure.Repositories.Order;

public sealed class WorkspaceOrderRepository(ECafeDbContext db) : IWorkspaceOrderRepository
{
    /// <summary>Aktiv hesabi, canli rolu ve secilmis restoran teyinati serhedini her oxuma sorgusunda saxlayir.</summary>
    private IQueryable<Domain.Entities.Restaurant> Restaurants(WorkspaceOrderScope scope, bool allAllowed = false)
        => db.Restaurants.AsNoTracking().Where(restaurant => (allAllowed || restaurant.Id == scope.RestaurantId) &&
            db.Users.Any(user => user.Id == scope.UserId && user.IsActive &&
                (scope.Role == RoleCode.SuperAdmin ? user.RoleId == (int)RoleCode.SuperAdmin :
                    restaurant.IsActive && db.UserRestaurants.Any(assignment => assignment.UserId == user.Id &&
                        assignment.RestaurantId == restaurant.Id && assignment.IsActive && assignment.RoleId == (int)scope.Role &&
                        (assignment.RoleId == (int)RoleCode.Owner || assignment.RoleId == (int)RoleCode.Manager)))));

    /// <summary>Basqa restoranin masasi, silinmis sessiya ve uyqunsuz rezervasiya elaqesi ile melumat acilmasini dayandirir.</summary>
    private IQueryable<OrderEntity> Orders(WorkspaceOrderScope scope)
    {
        var restaurantIds = Restaurants(scope).Select(restaurant => restaurant.Id);
        return db.Orders.AsNoTracking().Where(order => restaurantIds.Contains(order.RestaurantId) &&
            !order.Table.IsDeleted && order.Table.RestaurantId == order.RestaurantId &&
            (!order.TableSessionId.HasValue || order.TableSession != null && !order.TableSession.IsDeleted &&
                order.TableSession.RestaurantId == order.RestaurantId && order.TableSession.TableId == order.TableId &&
                order.ReservationId == order.TableSession.ReservationId) &&
            (!order.ReservationId.HasValue || order.Reservation != null && !order.Reservation.IsDeleted &&
                order.Reservation.RestaurantId == order.RestaurantId));
    }

    /// <summary>Melumat oxunmazdan evvel hemin canli serhed daxilinde restoranin saat qursagini qaytarir.</summary>
    public Task<string?> GetTimeZoneAsync(WorkspaceOrderScope scope, CancellationToken token)
        => Restaurants(scope).Select(restaurant => restaurant.TimeZone).SingleOrDefaultAsync(token);

    /// <summary>Restoran secimi ucun yalniz canli teyinata uygun ad ve zona metadatasini sehifeleyir; basqa restoran detali vermir.</summary>
    public async Task<PaginatedList<WorkspaceRestaurantOption>> GetRestaurantsAsync(WorkspaceOrderScope scope,
        WorkspaceRestaurantRequest request, CancellationToken token)
    {
        var query = Restaurants(scope, true);
        if (request.RestaurantId.HasValue) query = query.Where(restaurant => restaurant.Id == request.RestaurantId.Value);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(restaurant => restaurant.Name.ToLower().Contains(search) ||
                restaurant.BranchName != null && restaurant.BranchName.ToLower().Contains(search));
        }
        var pageNumber = PaginationFilterNormalizer.NormalizePageNumber(request.PageNumber);
        var pageSize = PaginationFilterNormalizer.NormalizePageSize(request.PageSize, 100, 100);
        var count = await query.CountAsync(token);
        var skip = (long)(pageNumber - 1) * pageSize;
        var page = skip >= count ? [] : await query.OrderBy(restaurant => restaurant.Name).ThenBy(restaurant => restaurant.Id)
            .Skip((int)skip).Take(pageSize).Select(restaurant => new WorkspaceRestaurantOption(restaurant.Id,
                restaurant.Name, restaurant.BranchName, RestaurantTimeZoneConverter.GetIanaTimeZoneId(restaurant.TimeZone))).ToListAsync(token);
        return new(page, count, pageNumber, pageSize);
    }

    /// <summary>Butun filtrleri sehifelemeden evvel SQL-de tetbiq edir; stabil siralama ve minimal proyeksiya ile N+1 yaratmir.</summary>
    public async Task<PaginatedList<WorkspaceOrderListItem>> GetPageAsync(WorkspaceOrderScope scope, WorkspaceOrderFilter filter,
        CancellationToken token)
    {
        var query = Orders(scope).Where(order => order.OpenedAt >= filter.StartUtc && order.OpenedAt < filter.EndUtc);
        if (filter.StatusId.HasValue) query = query.Where(order => order.StatusId == filter.StatusId.Value);
        var served = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served);
        var closed = StatusIds.Build(StatusType.Order, (int)OrderStatus.Closed);
        var cancelled = StatusIds.Build(StatusType.Order, (int)OrderStatus.Cancelled);
        if (filter.StatusGroup == WorkspaceOrderFilterFactory.Active)
            query = query.Where(order => order.StatusId != served && order.StatusId != closed && order.StatusId != cancelled);
        if (filter.StatusGroup == WorkspaceOrderFilterFactory.Completed)
            query = query.Where(order => order.StatusId == served || order.StatusId == closed);
        if (filter.StatusGroup == WorkspaceOrderFilterFactory.Cancelled)
            query = query.Where(order => order.StatusId == cancelled);
        if (filter.SourceId.HasValue) query = query.Where(order => order.SourceId == filter.SourceId.Value);
        if (filter.TableId.HasValue) query = query.Where(order => order.TableId == filter.TableId.Value);
        if (filter.Search != null)
        {
            var search = filter.Search;
            var numeric = int.TryParse(search.TrimStart('#'), out var parsed) ? parsed : 0;
            query = query.Where(order => order.Id == numeric || order.Table.TableNo == numeric ||
                (order.Table.Name != null && order.Table.Name.ToLower().Contains(search.ToLower())));
        }
        var count = await query.CountAsync(token);
        var skip = (long)(filter.PageNumber - 1) * filter.PageSize;
        var page = skip >= count ? [] : await query.OrderByDescending(order => order.OpenedAt).ThenByDescending(order => order.Id)
            .Skip((int)skip).Take(filter.PageSize).Select(WorkspaceOrderMapper.Summary).ToListAsync(token);
        return new(page, count, filter.PageNumber, filter.PageSize);
    }

    /// <summary>Baglanmis sifaris tarixcesini de eyni restoran serhedinde izlenmesiz oxuyur; mutable entity istemciye verilmir.</summary>
    public Task<OrderEntity?> GetByIdAsync(WorkspaceOrderScope scope, int orderId, CancellationToken token)
        => Orders(scope).Where(order => order.Id == orderId).Include(order => order.Table)
            .Include(order => order.OrderItems).Include(order => order.CancellationRequest)
            .AsSplitQuery().SingleOrDefaultAsync(token);
}
