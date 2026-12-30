using System.Data;
using System.Linq.Expressions;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Repositories.Reservation;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace ECafe.Tests;

internal sealed class ReservationOrderConversionFixture : IAsyncDisposable
{
    public ReservationProductOfferFixture B { get; } = new();
    public ECafeDbContext Db => B.Db;
    public ReservationOrderConversionManager Service { get; }
    public Mock<IAuditLogService> Audit { get; } = new();
    public Func<Task>? AtTableLock { get; set; }
    public List<string> Locks { get; } = [];

    /// <summary>Movcud A/B synthetic fixture-ni C ucun eylesmis musteri ve assigned waiter sessiyasi ile genisledir; prod data yoxdur.</summary>
    public ReservationOrderConversionFixture()
    {
        Db.Users.Add(new User { Id = 10, Name = "Test", Surname = "Waiter", Email = "waiter@example.test", Phone = "10",
            Password = "fixture", IsActive = true, RoleId = 4, SessionVersion = 1 });
        Db.UserRefreshTokens.Add(new UserRefreshToken { UserId = 10, SessionId = "device", TokenHash = "waiter-fixture", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        Db.UserRestaurants.Add(new UserRestaurant { UserId = 10, RestaurantId = 1, RoleId = 4, IsActive = true });
        Db.RolePermissions.AddRange(new RolePermission { RoleId = 4, PermissionId = (int)PermissionCode.ManageOrders },
            new RolePermission { RoleId = 4, PermissionId = (int)PermissionCode.RecordReservationArrival });
        var row = Db.Reservations.Single();
        row.SeatedAt = DateTime.UtcNow;
        row.StatusId = StatusIds.Reservation(ReservationStatus.Seated);
        Db.TableSessions.Add(new TableSession { Id = 77, RestaurantId = 1, TableId = 1, ReservationId = 100, CustomerUserId = 1,
            WaiterUserId = 10, OpenedAt = DateTime.UtcNow, StatusId = StatusIds.TableSession(TableSessionStatus.Open) });
        if (!Db.RestaurantContracts.Any(value => value.RestaurantId == 1))
            Db.RestaurantContracts.Add(new RestaurantContract { RestaurantId = 1, ContractNumber = "conversion-legacy",
                StartDate = DateTime.UnixEpoch, StatusId = StatusIds.Contract(ContractStatus.Active) });
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        var restaurants = new Mock<IRestaurantRepository>();
        restaurants.Setup(repo => repo.Query(It.IsAny<Expression<Func<Restaurant, bool>>?>())).Returns((Expression<Func<Restaurant, bool>>? predicate)
            => predicate is null ? Db.Restaurants.AsNoTracking() : Db.Restaurants.AsNoTracking().Where(predicate));
        restaurants.Setup(repo => repo.AcquireScheduleLockAsync(1, It.IsAny<CancellationToken>())).Callback(() => Locks.Add("restaurant")).Returns(Task.CompletedTask);
        var sessions = new Mock<IUserRefreshTokenRepository>();
        sessions.Setup(repo => repo.AcquireUserLockAsync(It.IsAny<int>())).Callback(() => Locks.Add("user")).Returns(Task.CompletedTask);
        var realSessions = new UserRefreshTokenRepository(Db);
        sessions.Setup(repo => repo.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
            .Returns((int actor, string device, DateTime now) => realSessions.HasActiveUserSessionAsync(actor, device, now));
        var tables = new Mock<ITableRepository>();
        tables.Setup(repo => repo.AcquireReservationLockAsync(1, 1, It.IsAny<CancellationToken>())).Returns(async () =>
        { Locks.Add("table"); if (AtTableLock is not null) await AtTableLock(); });
        var reservations = new Mock<IReservationRepository>();
        reservations.Setup(repo => repo.Query(It.IsAny<Expression<Func<Reservation, bool>>?>())).Returns((Expression<Func<Reservation, bool>>? predicate)
            => predicate is null ? Db.Reservations.AsNoTracking() : Db.Reservations.AsNoTracking().Where(predicate));
        var tx = new Mock<IApplicationDbTransaction>();
        tx.Setup(row => row.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var transactions = new Mock<IApplicationDbTransactionFactory>();
        transactions.Setup(row => row.BeginTransactionAsync(IsolationLevel.ReadCommitted, It.IsAny<CancellationToken>())).ReturnsAsync(tx.Object);
        var permission = new BaseRepository<RolePermission>(Db);
        var accessor = Mock.Of<IHttpContextAccessor>(value => value.HttpContext == B.Http);
        var selectionAccess = new ReservationSelectionAccess(new UserRepository(Db), sessions.Object, permission, restaurants.Object, accessor, TimeProvider.System);
        var access = new ReservationProductOfferAccess(selectionAccess, new UserRepository(Db), sessions.Object, permission, accessor, TimeProvider.System);
        Service = new(reservations.Object, new OrderRepository(Db), new BaseRepository<ReservationOrderConversion>(Db), permission,
            access, B.Service, sessions.Object, restaurants.Object, tables.Object, new ItemRepository(Db), transactions.Object,
            Audit.Object, Options.Create(new OrderCreationOptions()), TimeProvider.System, PackageAccessFixture.For(Db));
    }

    /// <summary>Raziliq customer principal ile yaradilirmis kimi real B service-den kecir; sonra C assigned waiter-a kecilir.</summary>
    public async Task<CreateReservationOrderConversionRequest> AcceptedAsync()
    {
        B.SignIn(1, 5);
        var offer = (await B.Service.QuoteAsync(100, new(Guid.NewGuid(), 2, 0, []), default)).Context.Offer!;
        var accepted = await B.Service.AcceptAsync(100, new(Guid.NewGuid(), offer.Id, offer.Revision, true), default);
        B.SignIn(10, 4);
        return new(Guid.NewGuid(), 77, offer.SelectionRevision, offer.Id, offer.Revision, accepted.Consent.Id);
    }

    public ValueTask DisposeAsync() => B.DisposeAsync();
}
