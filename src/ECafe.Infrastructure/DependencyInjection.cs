using ECafe.Application.Repositories.Category;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.FileType;
using ECafe.Application.Repositories.InventoryItem;
using ECafe.Application.Repositories.InventoryMovement;
using ECafe.Application.Repositories.InventoryMovementType;
using ECafe.Application.Repositories.Item;
using ECafe.Application.Repositories.LoginAttempt;
using ECafe.Application.Repositories.Notification;
using ECafe.Application.Repositories.Order;
using ECafe.Application.Repositories.PasswordResetToken;
using ECafe.Application.Repositories.Recipe;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.RestaurantContract;
using ECafe.Application.Repositories.RestaurantGroup;
using ECafe.Application.Repositories.Role;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.Unit;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserPasswordSetupToken;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Infrastructure.Authorization;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Category;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.FileType;
using ECafe.Infrastructure.Repositories.InventoryItem;
using ECafe.Infrastructure.Repositories.InventoryMovement;
using ECafe.Infrastructure.Repositories.InventoryMovementType;
using ECafe.Infrastructure.Repositories.Item;
using ECafe.Infrastructure.Repositories.LoginAttempt;
using ECafe.Infrastructure.Repositories.Notification;
using ECafe.Infrastructure.Repositories.Order;
using ECafe.Infrastructure.Repositories.PasswordResetToken;
using ECafe.Infrastructure.Repositories.Recipe;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.RestaurantContract;
using ECafe.Infrastructure.Repositories.RestaurantGroup;
using ECafe.Infrastructure.Repositories.Role;
using ECafe.Infrastructure.Repositories.Table;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.Unit;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserPasswordSetupToken;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Infrastructure.Redis;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Infrastructure.Services.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ECafe.Application.Repositories.Reservation;
using ECafe.Infrastructure.Repositories.Reservation;
using ECafe.Application.Repositories.ReservationPaymentInstruction;
using ECafe.Infrastructure.Repositories.ReservationPaymentInstruction;
using ECafe.Application.Repositories.ReservationPaymentProof;
using ECafe.Infrastructure.Repositories.ReservationPaymentProof;
using ECafe.Application.Repositories.ReservationRefund;
using ECafe.Infrastructure.Repositories.ReservationRefund;
using ECafe.Infrastructure.Services.RefundPayoutDetails;
using ECafe.Application.Services.RefundPayoutDetails.Abstract;
using ECafe.Infrastructure.Services.PaymentInstructionDetails;
using ECafe.Application.Services.PaymentInstructionDetails.Abstract;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Infrastructure.Services;
using ECafe.Application.Features.MobileApp;
using ECafe.Application.Services.Notification.Abstract;
namespace ECafe.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
        {
            var connStr = configuration.GetConnectionString("ECafeDb");
            if (string.IsNullOrWhiteSpace(connStr))
                throw new InvalidOperationException("Connection string 'ECafeDb' is missing.");

            services.AddScoped<PermissionCacheInvalidationInterceptor>();
            services.AddSingleton<Services.Realtime.RealtimeOutboxInterceptor>();
            services.AddScoped<Services.Realtime.OrderRealtimeRecipients>();
            services.AddScoped<Services.Realtime.RealtimeOutboxProcessor>();

            services.AddDbContext<ECafeDbContext>((serviceProvider, options) =>
                options
                    .UseNpgsql(connStr)
                    .AddInterceptors(serviceProvider.GetRequiredService<PermissionCacheInvalidationInterceptor>(),
                        serviceProvider.GetRequiredService<Services.Realtime.RealtimeOutboxInterceptor>()));

            services.AddScoped(typeof(IBaseRepository<>), typeof(BaseRepository<>));
            services.AddScoped<ECafe.Application.Repositories.Packages.IRestaurantPackageRepository, ECafe.Infrastructure.Repositories.RestaurantPackageRepository>();
            services.AddScoped<Application.Repositories.Feedback.IFeedbackRepository, Repositories.Feedback.FeedbackRepository>();
            services.AddScoped<Application.Repositories.ISiteHolidaySettingRepository, Repositories.SiteHolidaySettingRepository>();
            services.AddScoped<Application.Services.RestaurantCampaigns.ICampaignPublicationWriter, Services.Campaigns.CampaignPublicationWriter>();
            services.AddScoped<Application.Services.RestaurantCampaigns.ICampaignDiscovery, Services.Campaigns.CampaignDiscovery>();
            services.AddScoped<Services.Campaigns.CampaignEmailPreferences>();
            services.AddScoped<Services.Campaigns.CampaignEmailComposer>();
            services.AddScoped<Services.Campaigns.CampaignBroadcastProcessor>();
            services.AddScoped<Application.Services.Notification.Abstract.IAudienceNotificationWriter, Services.AudienceNotificationWriter>();
            services.AddScoped<Services.RestaurantDiscoveryProcessor>();
            services.AddScoped<Services.AudienceEmailProcessor>();
            services.AddScoped<Application.Repositories.Localization.ITranslationRepository, Repositories.Localization.TranslationRepository>();
            services.AddScoped<Repositories.ContentLocalization.ContentTranslationRepository>();
            services.AddScoped<Application.Repositories.ContentLocalization.IContentTranslationRepository>(provider => provider.GetRequiredService<Repositories.ContentLocalization.ContentTranslationRepository>());
            services.AddScoped<Application.Repositories.ContentLocalization.IContentTranslationQuery>(provider => provider.GetRequiredService<Repositories.ContentLocalization.ContentTranslationRepository>());
            services.AddScoped<Application.Repositories.ContentLocalization.IContentTranslationAccessRepository, Repositories.ContentLocalization.ContentTranslationAccessRepository>();
            services.AddScoped<Application.Repositories.ContentLocalization.IContentLanguageRepository, Repositories.ContentLocalization.ContentLanguageRepository>();
            services.AddScoped<Repositories.ContentLocalization.IContentTranslationStore, Repositories.ContentLocalization.CategoryTranslationStore>();
            services.AddScoped<Repositories.ContentLocalization.IContentTranslationStore, Repositories.ContentLocalization.ItemTranslationStore>();
            services.AddScoped<Repositories.ContentLocalization.IContentTranslationStore, Repositories.ContentLocalization.TableTranslationStore>();
            services.AddScoped<Repositories.ContentLocalization.IContentTranslationStore, Repositories.ContentLocalization.InventoryItemTranslationStore>();
            services.AddScoped<Repositories.ContentLocalization.IContentTranslationStore, Repositories.ContentLocalization.UnitTranslationStore>();
            services.AddSingleton<Application.Services.Localization.Abstract.ITranslationCache, Services.Localization.TranslationMemoryCache>();
            services.AddScoped<IPaymentGateway, SimulationPaymentGateway>();
            services.AddScoped<IOrderRefundGateway, SimulationPaymentGateway>();
            services.AddScoped<IApplicationDbTransactionFactory, EfApplicationDbTransactionFactory>();
            services.AddScoped<ECafe.Application.Services.VisitReviews.IVisitFeedbackWriteLock, ECafe.Infrastructure.Repositories.VisitFeedbackWriteLock>();
            services.AddScoped<INotificationChangeDispatcher, NotificationChangeDispatcher>();
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<ICustomerAccountClosureRepository, Repositories.User.CustomerAccountClosureRepository>();
            services.AddScoped<Application.Repositories.ProductAnnouncements.IProductAnnouncementRepository, Repositories.ProductAnnouncements.ProductAnnouncementRepository>();
            services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();
            services.AddScoped<IUserPasswordSetupTokenRepository, UserPasswordSetupTokenRepository>();
            services.AddScoped<IUserRefreshTokenRepository, UserRefreshTokenRepository>();
            services.AddScoped<ILoginAttemptRepository, LoginAttemptRepository>();
            services.AddScoped<IRoleRepository, RoleRepository>();
            services.AddScoped<IRestaurantRepository, RestaurantRepository>();
            services.AddScoped<IMobileAppPublicationStore, MobileAppPublicationStore>();
            services.AddScoped<IMobileReleaseArtifactService, LocalMobileReleaseArtifactService>();
            services.AddScoped<IMobilePushInstallationService, MobilePushInstallationService>();
            services.AddScoped<IMobilePushOutboxWriter, MobilePushOutboxWriter>();
            services.AddScoped<INotificationEmailOutboxWriter, NotificationEmailOutboxWriter>();
            services.AddScoped<MobilePushDeliveryProcessor>();
            services.AddHttpClient<IExpoPushTransport, ExpoPushTransport>(client =>
            {
                client.BaseAddress = new Uri("https://exp.host/--/api/v2/push/");
                client.Timeout = TimeSpan.FromSeconds(10);
            });
            services.AddScoped<IRestaurantScheduleRepository, RestaurantScheduleRepository>();
            services.AddScoped<IRestaurantGroupRepository, RestaurantGroupRepository>();
            services.AddScoped<IRestaurantContractRepository, RestaurantContractRepository>();
            services.AddScoped<IUserRestaurantRepository, UserRestaurantRepository>();
            services.AddScoped<ITableRepository, TableRepository>();
            services.AddScoped<ITableSessionRepository, TableSessionRepository>();
            services.AddScoped<IOrderRepository, OrderRepository>();
            services.AddScoped<IWorkspaceOrderRepository, WorkspaceOrderRepository>();
            services.AddScoped<IOrderRefundRepository, OrderRefundRepository>();
            services.AddScoped<IOrderItemCancellationRepository, OrderItemCancellationRepository>();
            services.AddScoped<Application.Repositories.Dashboard.IDashboardRepository, Repositories.Dashboard.DashboardRepository>();
            services.AddScoped<Application.Repositories.Dashboard.IDashboardReportRepository, Repositories.Dashboard.DashboardRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddScoped<IItemRepository, ItemRepository>();
            services.AddScoped<IFileRepository, FileRepository>();
            services.AddScoped<IFileTypeRepository, FileTypeRepository>();
            services.AddScoped<INotificationRepository, NotificationRepository>();
            services.AddScoped<IInventoryItemRepository, InventoryItemRepository>();
            services.AddScoped<IInventoryMovementRepository, InventoryMovementRepository>();
            services.AddScoped<IInventoryMovementTypeRepository, InventoryMovementTypeRepository>();
            services.AddScoped<IRecipeRepository, RecipeRepository>();
            services.AddScoped<IUnitRepository, UnitRepository>();
            services.AddScoped<IUserSessionStateCache, UserSessionStateCache>();
            services.AddScoped<IRealtimeSessionValidator, Services.DatabaseRealtimeSessionValidator>();
            services.AddScoped<IUserRestaurantAccessCache, UserRestaurantAccessCache>();
            services.AddScoped<IReservationRepository,ReservationRepository>();
            services.AddScoped<IReservationPaymentInstructionRepository, ReservationPaymentInstructionRepository>();
            services.AddScoped<IReservationPaymentProofRepository, ReservationPaymentProofRepository>();
            services.AddScoped<IReservationRefundRepository, ReservationRefundRepository>();
            services.AddSingleton<IRefundPayoutDetailsProtector, DataProtectionRefundPayoutDetailsProtector>();
            services.AddSingleton<IPaymentInstructionDetailsProtector, DataProtectionPaymentInstructionDetailsProtector>();
            return services;
        }
    }
}
