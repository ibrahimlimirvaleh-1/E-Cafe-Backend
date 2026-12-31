using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.ReservationPaymentInstruction;
using ECafe.Application.Repositories.ReservationPaymentProof;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.AuditLog.Concrete;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.PaymentInstructionDetails.Abstract;
using ECafe.Application.Services.Payments;
using ECafe.Application.Services.Payments.Concrete;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.TableSessions.Concrete;
using ECafe.Application.Services.Table.Concrete;
using ECafe.Application.Mappings;
using ECafe.Application.DTOs.Order;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Application.Services.Restaurant.Concrete;
using ECafe.Application.Services.Workflow.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Reservation;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.ReservationRefund;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.RestaurantContract;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Infrastructure.Services.Payments;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    /// <summary>Yeni GUID bazasinda yalniz menyu/rol/sessiya qurur; rezervasiya, secim ve sifaris testin real xidmetlerinden yaranir.</summary>
    private static async Task<Database> PreselectionDDatabaseAsync()
    {
        var f = await Database.CreateAsync(10);
        try
        {
            await using var db = f.Context();
            db.Orders.RemoveRange(await db.Orders.ToListAsync());
            var customer = await db.Users.SingleAsync(row => row.Id == 1001);
            customer.RoleId = 5; customer.SessionVersion = 1;
            db.UserRestaurants.RemoveRange(await db.UserRestaurants.Where(row => row.UserId == 1001).ToListAsync());
            foreach (var (id, role) in new[] { (1002, 6), (1003, 4), (1004, 3) })
            {
                if (id != 1002)
                {
                    db.Users.Add(new User { Id = id, Name = "D test", Surname = role.ToString(), Email = $"d{id}@example.test",
                        Phone = id.ToString(), Password = "fixture-not-authentication", IsActive = true, RoleId = role, SessionVersion = 1 });
                    db.UserRestaurants.Add(new UserRestaurant { UserId = id, RestaurantId = 1001, RoleId = role, IsActive = true });
                }
                else (await db.Users.SingleAsync(row => row.Id == id)).SessionVersion = 1;
            }
            foreach (var id in new[] { 1001, 1002, 1003, 1004 })
                db.UserRefreshTokens.Add(new UserRefreshToken { UserId = id, SessionId = DDevice(id), TokenHash = $"synthetic-{id}", ExpiresAt = DateTime.UtcNow.AddDays(1) });
            db.RestaurantContracts.Add(new RestaurantContract { RestaurantId = 1001, ContractNumber = "D-local-only", PaymentPolicyId = 1,
                StartDate = DateTime.UtcNow.AddDays(-1), StatusId = StatusIds.Contract(ContractStatus.Active) });
            var restaurant = await db.Restaurants.SingleAsync();
            restaurant.TimeZone = "UTC"; restaurant.NoShowGraceMinutes = 30;
            foreach (var day in Enum.GetValues<DayOfWeek>())
                restaurant.WorkingHours.Add(new RestaurantWorkingHour { DayOfWeek = day, OpensAt = TimeOnly.MinValue, ClosesAt = TimeOnly.MinValue, CloseDayOffset = 1 });
            await db.SaveChangesAsync();
            return f;
        }
        catch { await f.DisposeAsync(); throw; }
    }

    /// <summary>Movcud A/B/C testleri ile eyni sintetik cihaz adlarini saxlayir; real token yaratmir.</summary>
    private static string DDevice(int actor) => actor == 1001 ? "selection-device" : actor == 1003 ? "conversion-device" : $"d-device-{actor}";

    /// <summary>Yalniz fixture hesabinin principalini yaradir; xidmetde DB sessiyasi, rol ve filial teyinati yeniden yoxlanir.</summary>
    private static IHttpContextAccessor DAccessor(int actor)
    {
        var role = actor switch { 1001 => 5, 1002 => 6, 1003 => 4, 1004 => 3, _ => throw new ArgumentOutOfRangeException(nameof(actor)) };
        var http = new DefaultHttpContext { User = new(new ClaimsIdentity([new(AuthenticationClaimTypes.UserId, actor.ToString()),
            new(ClaimTypes.Role, role.ToString()), new(AuthenticationClaimTypes.RestaurantId, "1001"),
            new(AuthenticationClaimTypes.SessionVersion, "1"), new(AuthenticationClaimTypes.SessionId, DDevice(actor))], "D-fixture")) };
        http.Request.Headers[RequestHeaderNames.ActiveRoleId] = role.ToString();
        http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "1001";
        return new HttpContextAccessor { HttpContext = http };
    }

    /// <summary>Audit yazisini biznes transaction-i ile eyni lokal DB konteksinde saxlayir.</summary>
    private static IAuditLogService DAudit(ECafeDbContext db, IHttpContextAccessor accessor)
        => new AuditLogManager(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            new BaseRepository<AuditLog>(db), new BaseRepository<OutboxEvent>(db));

    /// <summary>Menecer ayarini real user/permission/repository/kilid ve audit xidmetleri ile isledir.</summary>
    private static ReservationPreselectionManager DSettings(ECafeDbContext db)
    {
        var accessor = DAccessor(1004);
        return new(new RestaurantRepository(db), new UserRepository(db), new UserRefreshTokenRepository(db), new BaseRepository<RolePermission>(db),
            new Transactions(db), DAudit(db, accessor), accessor, TimeProvider.System, PackageAccessFixture.For(db));
    }

    /// <summary>Yaradilis, gelis, eylesme ve baglanisi movcud real rezervasiya xidmetinden kecirir; xarici fayl/bildiris adapterleri sintetikdir.</summary>
    private static ReservationManager DReservations(ECafeDbContext db, int actor = 1001, INotificationService? notifications = null)
    {
        var accessor = DAccessor(actor);
        var mapper = Mock.Of<IMapper>();
        var configuration = new ConfigurationBuilder().Build();
        var restaurants = new RestaurantRepository(db);
        var assignments = new UserRestaurantRepository(db);
        var reservations = new ReservationRepository(db);
        var audit = DAudit(db, accessor);
        var workflow = new WorkflowActionManager(accessor, mapper, configuration, new BaseRepository<WorkflowActionRule>(db), assignments,
            reservations, new ReservationRefundRepository(db));
        return new(accessor, mapper, configuration, new TableRepository(db), new TableSessionRepository(db), restaurants,
            new RestaurantDepositService(accessor, mapper, configuration, new BaseRepository<RestaurantDepositRule>(db), restaurants, audit),
            new RestaurantContractRepository(db), reservations, assignments, notifications ?? Mock.Of<INotificationService>(), audit,
            new Transactions(db), Mock.Of<IReservationPaymentInstructionRepository>(), Mock.Of<IReservationPaymentProofRepository>(),
            Mock.Of<IFileRepository>(), Mock.Of<IFileAccessUrlService>(), workflow, Mock.Of<IPaymentInstructionDetailsProtector>(),
            Mock.Of<ILogger<ReservationManager>>(), Options.Create(new ReservationTimingOptions()), SelectionService(db));
    }

    /// <summary>Hesabi real billing xidmeti ve aciq simulyasiya adapteri ile odeyir; bank ve production servise muraciet yoxdur.</summary>
    private static TableSessionBillingManager DBilling(ECafeDbContext db, int actor = 1001)
    {
        var accessor = DAccessor(actor);
        return new(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new TableSessionRepository(db), new BaseRepository<Payment>(db),
            new TableRepository(db), new UserRepository(db), new UserRestaurantRepository(db), new Transactions(db), new SimulationPaymentGateway(),
            new PaymentRuntime(Options.Create(new PaymentOptions()), new("Testing")), TimeProvider.System, DAudit(db, accessor), Mock.Of<INotificationService>());
    }

    /// <summary>Conversion-dan sonra teqdim etmeyi hemin mesul ofisiantin movcud order xidmetine baglayir.</summary>
    private static OrderManager DOrders(ECafeDbContext db)
    {
        var accessor = DAccessor(1003);
        var configuration = new ConfigurationBuilder().Build();
        var sessions = new TableSessionRepository(db);
        return new(accessor, Mock.Of<IMapper>(), configuration, new OrderRepository(db), new ItemRepository(db), sessions,
            new TableSessionManager(accessor, Mock.Of<IMapper>(), configuration, sessions, new UserRestaurantRepository(db)),
            new TableRepository(db), new Transactions(db), DAudit(db, accessor), Mock.Of<FluentValidation.IValidator<CreateWaiterOrderRequest>>(),
            Options.Create(new OrderCreationOptions()), TimeProvider.System, PackageAccessFixture.For(db));
    }

    /// <summary>Menyu ve restoran gorunusunu production projection/mapper ile hemin lokal DB-den oxuyur.</summary>
    private static RestaurantManager DPublicRestaurants(ECafeDbContext db)
    {
        var accessor = DAccessor(1001);
        var configuration = new ConfigurationBuilder().Build();
        var mapper = new MapperConfiguration(options => options.AddProfile<RestaurantProfile>(), Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateMapper();
        var restaurants = new RestaurantRepository(db);
        var audit = DAudit(db, accessor);
        return new(accessor, mapper, configuration, restaurants,
            new RestaurantDepositService(accessor, mapper, configuration, new BaseRepository<RestaurantDepositRule>(db), restaurants, audit),
            Mock.Of<ECafe.Application.Repositories.RestaurantGroup.IRestaurantGroupRepository>(),
            Mock.Of<ECafe.Application.Services.IEmailOutboxService>(), Mock.Of<ECafe.Application.Services.MinIO.Abstracts.IMinioService>(),
            new UserRestaurantRepository(db), Mock.Of<IFileRepository>(), audit, Mock.Of<ECafe.Application.Services.Auth.Abstract.IUserRestaurantAccessCache>(),
            Mock.Of<ILogger<RestaurantManager>>(), new UserRepository(db), Mock.Of<ECafe.Application.Services.Auth.Abstract.IPasswordSetupService>(),
            new Transactions(db), Mock.Of<ECafe.Application.Services.Restaurant.Schedule.IRestaurantScheduleService>(),
            new ECafe.Infrastructure.Services.Campaigns.CampaignDiscovery(db),
            new ECafe.Application.Services.RestaurantReviews.RestaurantReviewSummary(new BaseRepository<Review>(db)));
    }

    /// <summary>Masa boslugunu ve depozitini real availability qaydalarindan oxuyur.</summary>
    private static TableManager DTables(ECafeDbContext db)
    {
        var accessor = DAccessor(1001);
        var configuration = new ConfigurationBuilder().Build();
        var restaurants = new RestaurantRepository(db);
        var audit = DAudit(db, accessor);
        return new(accessor, Mock.Of<IMapper>(), configuration, new TableRepository(db), audit, restaurants,
            new RestaurantDepositService(accessor, Mock.Of<IMapper>(), configuration, new BaseRepository<RestaurantDepositRule>(db), restaurants, audit));
    }

    /// <summary>Masa sessiyasini mesul ofisiantin real scope yoxlamasindan kecirir.</summary>
    private static TableSessionManager DSessions(ECafeDbContext db)
        => new(DAccessor(1003), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new TableSessionRepository(db), new UserRestaurantRepository(db));

    /// <summary>Movcud gec gelis sorgusunu da sintetik cavab yerine real reservation/window qaydasindan oxuyur.</summary>
    private static ReservationArrivalManager DArrival(ECafeDbContext db)
    {
        var accessor = DAccessor(1001);
        return new(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new ReservationRepository(db), new TableRepository(db),
            new RestaurantRepository(db), new UserRestaurantRepository(db), new Transactions(db), Mock.Of<INotificationService>(),
            DAudit(db, accessor), Options.Create(new ReservationTimingOptions()), TimeProvider.System);
    }

    /// <summary>Yan panelin refund oxunusunu hemin own customer repository-si ile edir; olmayan refund saxta mebleg yaratmir.</summary>
    private static ECafe.Application.Services.ReservationRefund.Concrete.ReservationRefundManager DRefund(ECafeDbContext db)
    {
        var accessor = DAccessor(1001);
        return new(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new ReservationRepository(db),
            Mock.Of<IReservationPaymentProofRepository>(), new ReservationRefundRepository(db), Mock.Of<IFileRepository>(),
            new UserRestaurantRepository(db), new Transactions(db), DWorkflow(db),
            Mock.Of<ECafe.Application.Services.RefundPayoutDetails.Abstract.IRefundPayoutDetailsProtector>(),
            Mock.Of<IFileAccessUrlService>(), Mock.Of<ECafe.Application.Services.ReservationRefund.Abstract.IReservationRefundNotifier>(), DAudit(db, accessor));
    }

    /// <summary>Movcud is saati teklifi oxunusunu real repository-den edir; olmayan teklif 204-dir.</summary>
    private static ECafe.Application.Services.Restaurant.Schedule.RestaurantScheduleManager DSchedule(ECafeDbContext db)
    {
        var accessor = DAccessor(1001);
        return new(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            new ECafe.Infrastructure.Repositories.Restaurant.RestaurantScheduleRepository(db), new Transactions(db), new UserRestaurantRepository(db),
            Mock.Of<INotificationService>(), DAudit(db, accessor), TimeProvider.System);
    }

    /// <summary>Gorunen emelleri role ve aidiyyet qaydasi ile production workflow xidmetinden oxuyur.</summary>
    private static WorkflowActionManager DWorkflow(ECafeDbContext db)
        => new(DAccessor(1001), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new BaseRepository<WorkflowActionRule>(db),
            new UserRestaurantRepository(db), new ReservationRepository(db), new ReservationRefundRepository(db));
}
