using System.Data;
using System.Linq.Expressions;
using ECafe.Application.Repositories.Reservation;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace ECafe.Tests;

internal sealed class ReservationProductOfferFixture : IAsyncDisposable
{
    private readonly ReservationSelectionFixture _selection = new();
    public ECafeDbContext Db => _selection.Db;
    public DefaultHttpContext Http => _selection.Http;
    public ReservationProductOfferManager Service { get; }
    public bool ServiceIntervalOpen { get; set; } = true;
    public Func<Task>? AtTableLock { get; set; }
    public Func<Task>? AtServiceIntervalRead { get; set; }
    public List<string> LockOrder { get; } = [];

    /// <summary>A fixture-ni deyismeden B ucun iki mehsullu yeni immutable A versiyasi ve gelis yaradir; xarici servis yoxdur.</summary>
    public ReservationProductOfferFixture()
    {
        var reservation = Db.Reservations.Single();
        reservation.ArrivedAt = DateTime.UtcNow;
        reservation.ReservedAt = DateTime.UtcNow.AddMinutes(-5);
        Db.Items.Add(new Item { Id = 11, RestaurantId = 1, CategoryId = 1, Name = "Sandwich", BasePrice = 8,
            IsActive = true, IsAvailable = true, StatusId = StatusIds.Item(ItemStatus.Available) });
        Db.ReservationSelectionRevisions.Add(new ReservationSelectionRevision { ReservationId = 100, Revision = 2,
            RequestId = Guid.NewGuid(), RequestHash = "B seed", ActorUserId = 1, ChangedAt = DateTime.UtcNow,
            Lines = [new ReservationSelectionLine { ItemId = 10, Name = "Latte", InitialUnitPrice = 12, Quantity = 2, Note = "Az sekerli" },
                new ReservationSelectionLine { ItemId = 11, Name = "Sandwich", InitialUnitPrice = 7, Quantity = 1 }] });
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        var restaurants = new Mock<IRestaurantRepository>();
        restaurants.Setup(repo => repo.Query(It.IsAny<Expression<Func<Restaurant, bool>>?>()))
            .Returns((Expression<Func<Restaurant, bool>>? predicate) => predicate is null ? Db.Restaurants.AsNoTracking() : Db.Restaurants.AsNoTracking().Where(predicate));
        restaurants.Setup(repo => repo.AcquireScheduleLockAsync(1, It.IsAny<CancellationToken>()))
            .Callback(() => LockOrder.Add("restaurant")).Returns(Task.CompletedTask);
        var sessions = new Mock<IUserRefreshTokenRepository>();
        sessions.Setup(repo => repo.AcquireUserLockAsync(It.IsAny<int>())).Callback(() => LockOrder.Add("user")).Returns(Task.CompletedTask);
        var realSessions = new UserRefreshTokenRepository(Db);
        sessions.Setup(repo => repo.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
            .Returns((int actor, string device, DateTime now) => realSessions.HasActiveUserSessionAsync(actor, device, now));
        var tables = new Mock<ITableRepository>();
        tables.Setup(repo => repo.AcquireReservationLockAsync(1, 1, It.IsAny<CancellationToken>())).Returns(async () =>
        { LockOrder.Add("table"); if (AtTableLock is not null) await AtTableLock(); });
        var reservations = new Mock<IReservationRepository>();
        reservations.Setup(repo => repo.Query(It.IsAny<Expression<Func<Reservation, bool>>?>()))
            .Returns((Expression<Func<Reservation, bool>>? predicate) => predicate is null ? Db.Reservations.AsNoTracking() : Db.Reservations.AsNoTracking().Where(predicate));
        reservations.Setup(repo => repo.IsWithinReservationServiceIntervalAsync(1, 100, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { if (AtServiceIntervalRead is not null) await AtServiceIntervalRead(); return ServiceIntervalOpen; });
        var tx = new Mock<IApplicationDbTransaction>();
        tx.Setup(row => row.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var transactions = new Mock<IApplicationDbTransactionFactory>();
        transactions.Setup(row => row.BeginTransactionAsync(IsolationLevel.ReadCommitted, It.IsAny<CancellationToken>())).ReturnsAsync(tx.Object);
        var accessor = Mock.Of<IHttpContextAccessor>(row => row.HttpContext == Http);
        var permission = new BaseRepository<RolePermission>(Db);
        var selectionAccess = new ReservationSelectionAccess(new UserRepository(Db), sessions.Object, permission, restaurants.Object, accessor, TimeProvider.System);
        var access = new ReservationProductOfferAccess(selectionAccess, new UserRepository(Db), sessions.Object, permission, accessor, TimeProvider.System);
        var menu = new ItemRepository(Db);
        Service = new(reservations.Object, restaurants.Object, tables.Object, menu, new BaseRepository<ReservationSelectionRevision>(Db),
            new BaseRepository<ReservationProductOffer>(Db), new BaseRepository<ReservationProductConsent>(Db), selectionAccess,
            access, new ReservationProductOfferTerms(menu), transactions.Object, TimeProvider.System, PackageAccessFixture.For(Db));
    }

    /// <summary>Test profillerini A ile eyni canli auth fixture-si esasinda ayirir.</summary>
    public void SignIn(int actor, int role) => _selection.SignIn(actor, role);
    public ValueTask DisposeAsync() => _selection.DisposeAsync();
}
