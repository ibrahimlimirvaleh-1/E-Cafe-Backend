using System.Data;
using System.Security.Claims;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace ECafe.Tests;

internal sealed class ReservationPreselectionFixture : IAsyncDisposable
{
    public ECafeDbContext Db { get; } = new(new DbContextOptionsBuilder<ECafeDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    public DefaultHttpContext Http { get; } = new();
    public Mock<IRestaurantRepository> Restaurants { get; } = new();
    public Mock<IAuditLogService> Audit { get; } = new();
    public ReservationPreselectionManager Service { get; }
    public Func<Task>? AtLock { get; set; }

    /// <summary>Yalniz lokal in-memory repository-ler ve no-op transaction ile canli sessiya yoxlamasini tecrid edir.</summary>
    public ReservationPreselectionFixture()
    {
        Db.Restaurants.Add(new Restaurant { Id = 1, Name = "Test", Location = "Test", Phone = "100", IsActive = true });
        Db.RestaurantContracts.Add(new RestaurantContract { Id = 1, RestaurantId = 1, ContractNumber = "Test",
            StartDate = DateTime.UtcNow.AddDays(-1), StatusId = StatusIds.Contract(ContractStatus.Active) });
        Db.Users.Add(new User { Id = 1, Name = "Test", Surname = "Manager", Email = "manager@example.test", Phone = "100",
            Password = "test", IsActive = true, RoleId = (int)RoleCode.Manager, SessionVersion = 1 });
        Db.UserRestaurants.Add(new UserRestaurant { Id = 1, UserId = 1, RestaurantId = 1, IsActive = true, RoleId = (int)RoleCode.Manager });
        Db.UserRefreshTokens.Add(new UserRefreshToken { Id = 1, UserId = 1, SessionId = "test-device", TokenHash = "test",
            ExpiresAt = DateTime.UtcNow.AddDays(1) });
        Db.RolePermissions.Add(new RolePermission { RoleId = (int)RoleCode.Manager, PermissionId = (int)PermissionCode.EditRestaurantInfo });
        Db.SaveChanges();
        Http.User = new(new ClaimsIdentity([
            new(AuthenticationClaimTypes.UserId, "1"), new(ClaimTypes.Role, "3"),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, "test-device")], "test"));
        Http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1";
        Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "3";
        Restaurants.Setup(repo => repo.Query(null)).Returns(() => Db.Restaurants.AsNoTracking());
        Restaurants.Setup(repo => repo.QueryTracked(null)).Returns(() => Db.Restaurants);
        Restaurants.Setup(repo => repo.SaveChangesAsync()).Returns(() => Db.SaveChangesAsync());
        Restaurants.Setup(repo => repo.AcquireScheduleLockAsync(1, It.IsAny<CancellationToken>()))
            .Returns(async () => { if (AtLock != null) await AtLock(); });
        var tx = new Mock<IApplicationDbTransaction>();
        tx.Setup(value => value.DisposeAsync()).Returns(ValueTask.CompletedTask);
        var transactions = new Mock<IApplicationDbTransactionFactory>();
        transactions.Setup(value => value.BeginTransactionAsync(IsolationLevel.ReadCommitted, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tx.Object);
        var realSessions = new UserRefreshTokenRepository(Db);
        var sessions = new Mock<IUserRefreshTokenRepository>();
        sessions.Setup(repo => repo.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
            .Returns((int id, string device, DateTime now) => realSessions.HasActiveUserSessionAsync(id, device, now));
        Service = new(Restaurants.Object, new UserRepository(Db), sessions.Object,
            new BaseRepository<RolePermission>(Db), transactions.Object, Audit.Object,
            new HttpContextAccessor { HttpContext = Http }, TimeProvider.System, PackageAccessFixture.For(Db));
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
