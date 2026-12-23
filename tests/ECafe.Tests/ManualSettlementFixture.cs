using System.Data;
using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Payments.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moq;

namespace ECafe.Tests;

internal sealed class ManualSettlementFixture : IAsyncDisposable
{
    public ECafeDbContext Db { get; }
    public DefaultHttpContext Http { get; } = new();
    public Mock<IUserRefreshTokenRepository> Sessions { get; } = new();
    public Mock<IAuditLogService> Audit { get; } = new();
    public ManualSettlementManager Service { get; }
    public Func<Task>? BeforeTableLock { get; set; }

    /// <summary>Real EF repository-lərini qurur; yalnız PostgreSQL kilidi/transaction və audit sink-i mock-dur.</summary>
    private ManualSettlementFixture(ECafeDbContext db)
    {
        Db = db;
        Actor(2, RoleCode.Waiter);
        Sessions.Setup(row => row.HasActiveUserSessionAsync(It.IsAny<int>(), "device", It.IsAny<DateTime>())).ReturnsAsync(true);
        Sessions.Setup(row => row.AcquireUserLockAsync(It.IsAny<int>())).Returns(Task.CompletedTask);
        var tables = new Mock<ITableRepository>();
        tables.Setup(row => row.AcquireReservationLockAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { if (BeforeTableLock != null) await BeforeTableLock(); });
        var transaction = new Mock<IApplicationDbTransaction>();
        transaction.Setup(row => row.CommitAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var transactions = new Mock<IApplicationDbTransactionFactory>();
        transactions.Setup(row => row.BeginTransactionAsync(IsolationLevel.ReadCommitted, It.IsAny<CancellationToken>())).ReturnsAsync(transaction.Object);
        Service = new(Mock.Of<IHttpContextAccessor>(row => row.HttpContext == Http), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            new TableSessionRepository(db), new BaseRepository<Payment>(db), new BaseRepository<ManualSettlementOperation>(db), tables.Object,
            new UserRepository(db), new UserRestaurantRepository(db), Sessions.Object, new BaseRepository<RolePermission>(db),
            transactions.Object, TimeProvider.System, Audit.Object);
    }

    /// <summary>100 AZN təqdim edilmiş hesab, iki menecer/ofisiant və giriş üçün faktiki rol icazələri yaradır.</summary>
    public static async Task<ManualSettlementFixture> CreateAsync()
    {
        var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync();
        db.Restaurants.Add(new Restaurant { Id = 1, Name = "Test", Location = "Baku", Phone = "1", IsActive = true });
        db.Tables.Add(new Table { Id = 1, RestaurantId = 1, TableNo = 1, Capacity = 4 });
        for (var id = 1; id <= 6; id++)
            db.Users.Add(new User { Id = id, Name = "Test", Surname = "Private", Email = id + "@example.test", Phone = id.ToString(),
                Password = "test-only", RoleId = id == 2 ? 4 : id == 3 ? 3 : id == 4 ? 2 : id == 5 ? 1 : id == 6 ? 6 : 5, IsActive = true });
        db.UserRestaurants.AddRange(new UserRestaurant { Id = 1, UserId = 2, RestaurantId = 1, RoleId = 4, IsActive = true },
            new UserRestaurant { Id = 2, UserId = 3, RestaurantId = 1, RoleId = 3, IsActive = true });
        db.TableSessions.Add(new TableSession { Id = 1, RestaurantId = 1, TableId = 1, WaiterUserId = 2, CustomerUserId = 1,
            StatusId = StatusIds.TableSession(TableSessionStatus.Open), OpenedAt = DateTime.UtcNow });
        db.Orders.Add(new Order { Id = 1, RestaurantId = 1, TableId = 1, TableSessionId = 1, WaiterUserId = 2,
            StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served), ServedAt = DateTime.UtcNow,
            OrderItems = [new OrderItem { Id = 1, ItemId = 1, NameSnapshot = "Tea", Quantity = 1, UnitPrice = 100, UnitPriceSnapshot = 100, LineTotal = 100 }] });
        await db.SaveChangesAsync();
        return new(db);
    }

    /// <summary>Token və seçilmiş aktiv restoran/rol header-lərini eyni istifadəçi üçün qurur.</summary>
    public void Actor(int id, RoleCode role)
    {
        Http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", id.ToString()), new Claim(ClaimTypes.Role, ((int)role).ToString()),
            new Claim("sessionId", "device"), new Claim("sessionVersion", "0")], "test"));
        Http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1";
        Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = ((int)role).ToString();
    }

    /// <summary>Yalnız öz sintetik EF bazasının resursunu bağlayır.</summary>
    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
