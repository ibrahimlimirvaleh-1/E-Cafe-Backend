using System.Data;
using System.Linq.Expressions;
using System.Security.Claims;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Reservation;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace ECafe.Tests;

internal sealed class ReservationSelectionFixture : IAsyncDisposable
{
    public ECafeDbContext Db { get; } = new(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    public DefaultHttpContext Http { get; } = new();
    public ReservationSelectionManager Service { get; }
    public Func<Task>? AtTableLock { get; set; }
    public List<string> LockOrder { get; } = [];

    /// <summary>Canli servissiz iki musteri, menecer ve ilkin snapshot yaradir; burada transaction no-op oldugu ucun rollback PG-de ayrica yoxlanir.</summary>
    public ReservationSelectionFixture()
    {
        Db.Statuses.Add(new Status { Id = StatusIds.Reservation(ReservationStatus.Confirmed), Name = "Confirmed", StatusTypeId = 1 });
        Db.Restaurants.Add(new Restaurant { Id = 1, Name = "Test", Location = "Test", Phone = "100", IsActive = true });
        Db.RestaurantContracts.Add(new RestaurantContract { Id = 1, RestaurantId = 1, ContractNumber = "Test",
            StartDate = DateTime.UtcNow.AddDays(-1), StatusId = StatusIds.Contract(ContractStatus.Active) });
        Db.Categories.Add(new Category { Id = 1, RestaurantId = 1, Name = "Test", Slug = "test", IsActive = true });
        Db.Tables.Add(new Table { Id = 1, RestaurantId = 1, TableNo = 1, Capacity = 2, IsActive = true });
        Db.Items.Add(new Item { Id = 10, RestaurantId = 1, CategoryId = 1, Name = "Changed name", BasePrice = 20,
            IsActive = true, IsAvailable = true, StatusId = StatusIds.Item(ItemStatus.Available) });
        foreach (var (id, role) in new[] { (1, 5), (2, 3), (3, 5) })
        {
            Db.Users.Add(new User { Id = id, Name = "Test", Surname = "User", Email = $"test{id}@example.test", Phone = id.ToString(),
                Password = "test", IsActive = true, RoleId = role, SessionVersion = 1 });
            Db.UserRefreshTokens.Add(new UserRefreshToken { Id = id, UserId = id, SessionId = "device", TokenHash = $"test{id}",
                ExpiresAt = DateTime.UtcNow.AddDays(1) });
        }
        Db.UserRestaurants.Add(new UserRestaurant { Id = 1, UserId = 2, RestaurantId = 1, RoleId = 3, IsActive = true });
        Db.RolePermissions.Add(new RolePermission { RoleId = 3, PermissionId = (int)PermissionCode.ManageReservations });
        Db.Reservations.Add(new Reservation { Id = 100, CustomerUserId = 1, RestaurantId = 1, TableId = 1, PeopleCount = 2,
            StatusId = StatusIds.Reservation(ReservationStatus.Confirmed), ReservedAt = DateTime.UtcNow.AddHours(1),
            NoShowDeadlineAt = DateTime.UtcNow.AddHours(2), DepositAmount = 5,
            SelectionRevisions = [new ReservationSelectionRevision { Revision = 1, RequestId = Guid.NewGuid(), RequestHash = "initial",
                ActorUserId = 1, ChangedAt = DateTime.UtcNow, Lines = [new ReservationSelectionLine { ItemId = 10,
                    Name = "Latte", InitialUnitPrice = 12, Quantity = 3, Note = "Az sekerli" }] }] });
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        SignIn(1, 5);
        var restaurants = new Mock<IRestaurantRepository>();
        restaurants.Setup(repo => repo.Query(It.IsAny<Expression<Func<Restaurant, bool>>?>()))
            .Returns((Expression<Func<Restaurant, bool>>? predicate) => predicate is null
                ? Db.Restaurants.AsNoTracking() : Db.Restaurants.AsNoTracking().Where(predicate));
        restaurants.Setup(repo => repo.GetReservationPreselectionEnabledAsync(1, It.IsAny<CancellationToken>()))
            .Returns(() => Db.Restaurants.Select(row => (bool?)row.ReservationPreselectionEnabled).SingleAsync());
        restaurants.Setup(repo => repo.AcquireScheduleLockAsync(1, It.IsAny<CancellationToken>()))
            .Callback(() => LockOrder.Add("restaurant")).Returns(Task.CompletedTask);
        var tables = new Mock<ITableRepository>();
        tables.Setup(repo => repo.AcquireReservationLockAsync(1, 1, It.IsAny<CancellationToken>()))
            .Returns(async () => { LockOrder.Add("table"); if (AtTableLock is not null) await AtTableLock(); });
        var sessions = new Mock<IUserRefreshTokenRepository>();
        sessions.Setup(repo => repo.AcquireUserLockAsync(It.IsAny<int>()))
            .Callback(() => LockOrder.Add("user")).Returns(Task.CompletedTask);
        var realSessions = new UserRefreshTokenRepository(Db);
        sessions.Setup(repo => repo.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
            .Returns((int id, string device, DateTime now) => realSessions.HasActiveUserSessionAsync(id, device, now));
        var transaction = new Mock<IApplicationDbTransaction>();
        transaction.Setup(row => row.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var transactions = new Mock<IApplicationDbTransactionFactory>();
        transactions.Setup(row => row.BeginTransactionAsync(IsolationLevel.ReadCommitted, It.IsAny<CancellationToken>())).ReturnsAsync(transaction.Object);
        var access = new ReservationSelectionAccess(new UserRepository(Db), sessions.Object, new BaseRepository<RolePermission>(Db),
            restaurants.Object, new HttpContextAccessor { HttpContext = Http }, TimeProvider.System);
        Service = new(new ReservationRepository(Db), restaurants.Object, tables.Object, new BaseRepository<ReservationSelectionRevision>(Db),
            new BaseRepository<Item>(Db), access, transactions.Object, TimeProvider.System, PackageAccessFixture.For(Db));
    }

    /// <summary>Sinaq principalini tam deyisir; kohne profilden icaze miras qalmir.</summary>
    public void SignIn(int actor, int role)
    {
        Http.User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, actor.ToString()), new(ClaimTypes.Role, role.ToString()),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "device")], "test"));
        Http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1";
        Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = role.ToString();
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
