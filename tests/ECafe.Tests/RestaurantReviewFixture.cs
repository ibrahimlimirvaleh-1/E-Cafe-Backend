using System.Security.Claims;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace ECafe.Tests;

internal sealed class RestaurantReviewFixture : IAsyncDisposable
{
    internal const int RestaurantId = 8301;
    internal const int Customer = 8301;
    internal const int Other = 8302;
    internal const int Manager = 8303;
    internal const int Admin = 8304;
    internal const int Owner = 8305;
    internal const int Waiter = 8306;
    internal const int Kitchen = 8307;
    internal const int SecondManager = 8308;
    internal const int VisitId = 8401;
    internal ECafeDbContext Db { get; }
    internal DefaultHttpContext Http { get; } = new();
    internal RestaurantReviewManager Service { get; }
    internal RestaurantReviewSummary Summary { get; }

    /// <summary>Həqiqi servis və repository-ləri yalnız sintetik GUID yaddaşına və ya ayrıca verilmiş lokal PG bazasına bağlayır.</summary>
    internal RestaurantReviewFixture(ECafeDbContext? db = null)
    {
        Db = db ?? new(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http = Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == Http);
        Service = CreateService(Db, http);
        Summary = new(new BaseRepository<Review>(Db));
        Actor();
    }

    /// <summary>HTTP testində də request-in həqiqi principal və header-lərini ayrıca scoped DB-yə bağlayır.</summary>
    internal static RestaurantReviewManager CreateService(ECafeDbContext db, IHttpContextAccessor http)
    {
        var restaurants = new RestaurantRepository(db);
        var users = new UserRepository(db);
        var realSessions = new UserRefreshTokenRepository(db);
        IUserRefreshTokenRepository sessions = realSessions;
        if (!db.Database.IsRelational())
        {
            var mock = new Mock<IUserRefreshTokenRepository>();
            mock.Setup(row => row.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
                .Returns((int id, string device, DateTime now) => realSessions.HasActiveUserSessionAsync(id, device, now));
            sessions = mock.Object;
        }
        var permissions = new BaseRepository<RolePermission>(db);
        var customerAccess = new ReservationSelectionAccess(users, sessions, permissions, restaurants, http, TimeProvider.System);
        var managerAccess = new RestaurantCampaignAccess(restaurants, users, sessions, permissions, http, TimeProvider.System);
        var access = new RestaurantReviewAccess(customerAccess, managerAccess, users, sessions, permissions, http, TimeProvider.System);
        var reviews = new BaseRepository<Review>(db);
        return new(reviews, new BaseRepository<ReviewVisitState>(db), new BaseRepository<ReviewReaction>(db),
            new BaseRepository<ReviewReply>(db), new BaseRepository<ReviewReport>(db), new BaseRepository<ReviewOperation>(db),
            new BaseRepository<AuditLog>(db), new TableSessionRepository(db), restaurants, sessions,
            new RestaurantCampaignTestTransactions(db), access, new RestaurantReviewSummary(reviews), TimeProvider.System);
    }

    /// <summary>Hər sınaq sorğusunda yeni scoped context davranışı kimi tracker-i təmizləyir; profil header-i özü DB hüququ yaratmır.</summary>
    internal void Actor(int id = Customer, int? selectedRole = null, int restaurantId = RestaurantId, int version = 1)
    {
        Db.ChangeTracker.Clear();
        var role = Role(id);
        Http.User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, id.ToString()),
            new(ClaimTypes.Role, role.ToString()), new(AuthenticationClaimTypes.SessionVersion, version.ToString()),
            new(AuthenticationClaimTypes.SessionId, "review-" + id)], "test"));
        Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = (selectedRole ?? role).ToString();
        Http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = restaurantId.ToString();
    }

    /// <summary>Sintetik real xidmət faktını, boş xarici provayderləri və müxtəlif canlı rolları qurur; istehsal data-sı istifadə olunmur.</summary>
    internal async Task SeedAsync()
    {
        foreach (var role in new[] { 1, 2, 3, 4, 5, 6 })
            if (!await Db.Roles.AnyAsync(row => row.Id == role)) Db.Roles.Add(new Role { Id = role, Name = "Review role " + role });
        foreach (var permission in new[] { PermissionCode.EditRestaurantInfo, PermissionCode.ModerateRestaurantReviews })
            if (!await Db.Permissions.AnyAsync(row => row.Id == (int)permission))
                Db.Permissions.Add(new Permission { Id = (int)permission, Name = permission.ToString() });
        foreach (var pair in new[] { (Role: 3, Permission: (int)PermissionCode.EditRestaurantInfo), (Role: 1, Permission: 33) })
            if (!await Db.RolePermissions.AnyAsync(row => row.RoleId == pair.Role && row.PermissionId == pair.Permission))
                Db.RolePermissions.Add(new RolePermission { RoleId = pair.Role, PermissionId = pair.Permission });
        foreach (var id in Enumerable.Range(Customer, 8))
        {
            Db.Users.Add(new User { Id = id, Name = "First" + id, Surname = "PRIVATE_SURNAME", Email = "private" + id + "@example.test",
                Phone = "private-" + id, Password = "synthetic", RoleId = Role(id), IsActive = true, SessionVersion = 1 });
            Db.UserRefreshTokens.Add(new UserRefreshToken { UserId = id, SessionId = "review-" + id, TokenHash = "synthetic-review-" + id,
                ExpiresAt = DateTime.UtcNow.AddDays(1), MfaVerified = true });
        }
        foreach (var id in new[] { RestaurantId, RestaurantId + 1 })
            Db.Restaurants.Add(new Restaurant { Id = id, Name = "Review restaurant " + id, Location = "Synthetic", Phone = "review-" + id, IsActive = true,
                RatingAverage = 4.8m, RatingCount = 999,
                Contracts = [new() { ContractNumber = "REVIEW-" + id, StatusId = StatusIds.Contract(ContractStatus.Active) }] });
        foreach (var id in new[] { Manager, SecondManager, Owner, Waiter, Kitchen })
            Db.UserRestaurants.Add(new UserRestaurant { UserId = id, RestaurantId = RestaurantId, RoleId = Role(id), IsActive = true });
        Db.Tables.Add(new Table { Id = RestaurantId, RestaurantId = RestaurantId, TableNo = 1, Capacity = 2, Name = "Synthetic", IsActive = true });
        Db.Categories.Add(new Category { Id = RestaurantId, RestaurantId = RestaurantId, Name = "Synthetic", Slug = "review-synthetic", IsActive = true });
        Db.Items.Add(new Item { Id = RestaurantId, RestaurantId = RestaurantId, CategoryId = RestaurantId, Name = "Synthetic", BasePrice = 10,
            StatusId = StatusIds.Item(ItemStatus.Available), IsActive = true, IsAvailable = true });
        await Db.SaveChangesAsync();
        await VisitAsync(VisitId);
        Actor();
    }

    /// <summary>Müştəriyə bağlı bağlanmış hesab və ən az bir təqdim edilmiş sətir yaradır; bank ödənişi saxtalaşdırılmır.</summary>
    internal async Task VisitAsync(int id, int customer = Customer)
    {
        Db.TableSessions.Add(new TableSession { Id = id, RestaurantId = RestaurantId, TableId = RestaurantId, CustomerUserId = customer,
            StatusId = StatusIds.TableSession(TableSessionStatus.Closed), OpenedAt = DateTime.UtcNow.AddHours(-2), ClosedAt = DateTime.UtcNow.AddHours(-1),
            Orders = [new Order { RestaurantId = RestaurantId, TableId = RestaurantId, CustomerUserId = customer, SourceId = 2,
                OpenedAt = DateTime.UtcNow.AddHours(-2), StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served),
                ServedAt = DateTime.UtcNow.AddHours(-1), OrderItems = [new OrderItem { ItemId = RestaurantId, NameSnapshot = "Synthetic", Quantity = 1,
                    UnitPrice = 10, UnitPriceSnapshot = 10, LineTotal = 10 }] }] });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    /// <summary>Təsdiqlənmiş müqavilədəki qlobal rolları test actor-larına uyğun qaytarır.</summary>
    private static int Role(int id) => id switch { Admin => 1, Owner => 2, Manager or SecondManager => 3, Waiter => 4, Kitchen => 6, _ => 5 };

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
