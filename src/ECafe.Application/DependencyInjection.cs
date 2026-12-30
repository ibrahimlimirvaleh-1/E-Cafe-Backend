using ECafe.Application.Mappings;
using ECafe.Application.Services;
using ECafe.Application.Services.Payments;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Application.Services.Payments.Concrete;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.AuditLog.Concrete;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Application.Services.Category.Abstract;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.Geocoding.Abstract;
using ECafe.Application.Services.Geocoding.Concrete;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.Item.Abstract;
using ECafe.Application.Services.Item.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.Restaurant.Abstract;
using ECafe.Application.Services.RestaurantGroup.Abstract;
using ECafe.Application.Services.RestaurantGroup.Concrete;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Application.Services.RestaurantContract.Concrete;
using ECafe.Application.Services.Restaurant.Concrete;
using ECafe.Application.Services.Table.Abstract;
using ECafe.Application.Services.Table.Concrete;
using ECafe.Application.Services.TableSessions.Abstract;
using ECafe.Application.Services.TableSessions.Concrete;
using ECafe.Application.Services.Orders;
using ECafe.Application.Services.Orders.Abstract;
using ECafe.Application.Services.Orders.Concrete;
using ECafe.Application.Services.User.Abstract;
using ECafe.Application.Services.User.Concrete;
using ECafe.Application.Services.Workflow.Abstract;
using ECafe.Application.Services.Workflow.Concrete;
using ECafe.Application.Validation;
using ECafe.Infrastructure.Services.MinIO;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Notification.Concrete;
using ECafe.Application.Services.Outbox.Abstract;
using ECafe.Application.Services.Outbox.Concrete;
using ECafe.Application.Services.InventoryItem.Abstract;
using ECafe.Application.Services.InventoryItem.Concrete;
using ECafe.Application.Services.InventoryMovement.Abstract;
using ECafe.Application.Services.InventoryMovement.Concrete;
using ECafe.Application.Common.Errors;
using ECafe.Domain.Exceptions;
using ECafe.Application.Services.Recipe.Abstract;
using ECafe.Application.Services.Recipe.Concrete;
using ECafe.Application.Services.Monitoring.Abstract;
using ECafe.Application.Services.Monitoring.Concrete;
using Microsoft.Extensions.Configuration;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Application.Services.ReservationRefund.Abstract;
using ECafe.Application.Services.ReservationRefund.Concrete;

namespace ECafe.Application
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddApplication(this IServiceCollection services)
        {

            services.AddMediatR(cfg =>
                cfg.RegisterServicesFromAssembly(typeof(DependencyInjection).Assembly));

            services.AddAutoMapper(_ => { }, typeof(DependencyInjection).Assembly);


            services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));

            services.AddSingleton<IErrorMessageProvider, ErrorMessageProvider>();
            services.AddSingleton<Services.Localization.TranslationBootstrap>();
            services.AddSingleton<Services.Localization.Abstract.ITextLocalizer, Services.Localization.Concrete.TextLocalizer>();
            services.AddScoped<Services.Localization.Abstract.ITranslationService, Services.Localization.Concrete.TranslationManager>();
            services.AddScoped<Services.Localization.Abstract.INotificationTextService, Services.Localization.Concrete.NotificationTextService>();
            services.AddScoped<Services.ContentLocalization.Abstract.IContentTranslationService, Services.ContentLocalization.Concrete.ContentTranslationManager>();
            services.AddScoped<Services.ContentLocalization.Abstract.IContentTranslationAccessService, Services.ContentLocalization.Concrete.ContentTranslationAccessManager>();
            services.AddScoped<Services.ContentLocalization.Abstract.IContentTranslationReader, Services.ContentLocalization.Concrete.ContentTranslationReader>();
            services.AddSingleton<ICriticalEventReporter, NoopCriticalEventReporter>();
            services.AddScoped<IMinioService, MinioManager>();
            services.AddScoped<AuditLogManager>();
            services.AddScoped<IAuditLogService>(provider => provider.GetRequiredService<AuditLogManager>());
            services.AddScoped<IAuditOutboxProcessor>(provider => provider.GetRequiredService<AuditLogManager>());
            services.AddScoped<IAuthService, AuthManager>();
            services.AddScoped<IMfaService, MfaManager>();
            services.AddScoped<IMfaSessionGuard, MfaSessionGuard>();
            services.AddScoped<IMfaCredentialService, MfaCredentialService>();
            services.AddScoped<IMfaSecurityNotifier, MfaSecurityNotifier>();
            services.AddOptions<MfaOptions>().Configure<IConfiguration>((options, configuration) =>
                configuration.GetSection(MfaOptions.SectionName).Bind(options));
            services.AddScoped<IUserSessionService, UserSessionManager>();
            services.AddScoped<ILoginAttemptService, LoginAttemptManager>();
            services.AddScoped<IPasswordSetupService, PasswordSetupManager>();
            services.AddScoped<IPasswordResetService, PasswordResetManager>();
            services.AddScoped<IEmailChangeService, EmailChangeManager>();
            services.AddScoped<ICustomerAccountDeletionService, CustomerAccountDeletionManager>();
            services.AddScoped<Services.ProductAnnouncements.IProductAnnouncementService, Services.ProductAnnouncements.ProductAnnouncementManager>();
            services.AddScoped<Services.ProductAnnouncements.IProductAnnouncementMedia, Services.ProductAnnouncements.ProductAnnouncementMedia>();
            services.AddSingleton<Services.SiteAppearance.SiteHolidayPublicCache>();
            services.AddScoped<Services.SiteAppearance.ISiteHolidayService, Services.SiteAppearance.SiteHolidayManager>();
            services.AddScoped<Services.RestaurantCampaigns.IRestaurantCampaignAccess, Services.RestaurantCampaigns.RestaurantCampaignAccess>();
            services.AddScoped<Services.RestaurantCampaigns.IRestaurantCampaignService, Services.RestaurantCampaigns.RestaurantCampaignManager>();
            services.AddScoped<Services.RestaurantReviews.RestaurantReviewAccess>();
            services.AddScoped<Services.RestaurantReviews.IRestaurantReviewService, Services.RestaurantReviews.RestaurantReviewManager>();
            services.AddScoped<Services.RestaurantReviews.IRestaurantReviewSummary, Services.RestaurantReviews.RestaurantReviewSummary>();
            services.AddScoped<Services.VisitReviews.VisitFeedbackManager>();
            services.AddScoped<Services.Feedback.IFeedbackAudienceAccessPolicy, Services.Feedback.CustomerFeedbackAudiencePolicy>();
            services.AddScoped<Services.Feedback.IFeedbackAudienceAccessPolicy, Services.Feedback.ManagerFeedbackAudiencePolicy>();
            services.AddScoped<Services.Feedback.IFeedbackAudienceAccessPolicy, Services.Feedback.PlatformFeedbackAudiencePolicy>();
            services.AddScoped<Services.Feedback.CustomerFeedbackAccess>();
            services.AddScoped<Services.Feedback.CustomerFeedbackMedia>();
            services.AddScoped<Services.Feedback.CustomerFeedbackNotifications>();
            services.AddScoped<Services.Feedback.ICustomerFeedbackService, Services.Feedback.CustomerFeedbackManager>();
            services.AddScoped<IEmailService, EmailManager>();
            services.AddScoped<EmailOutboxManager>();
            services.AddScoped<IEmailOutboxService>(provider => provider.GetRequiredService<EmailOutboxManager>());
            services.AddScoped<IEmailOutboxProcessor>(provider => provider.GetRequiredService<EmailOutboxManager>());
            services.AddScoped<IRestaurantService, RestaurantManager>();
            services.AddScoped<Services.Restaurant.Schedule.IRestaurantScheduleService, Services.Restaurant.Schedule.RestaurantScheduleManager>();
            services.AddScoped<IRestaurantDepositService, RestaurantDepositService>();
            services.AddScoped<IRestaurantGroupService, RestaurantGroupManager>();
            services.AddScoped<IContractDocumentGenerator, ContractDocumentGenerator>();
            services.AddScoped<IContractFileService, ContractFileService>();
            services.AddScoped<IRestaurantContractService, RestaurantContractManager>();
            services.AddScoped<IUserService, UserManager>();
            services.AddScoped<ITableService, TableManager>();
            services.AddScoped<ITableSessionService, TableSessionManager>();
            services.AddScoped<IWalkInTableSessionService, WalkInTableSessionManager>();
            services.AddScoped<ITableSessionCloseReviewService, TableSessionCloseReviewManager>();
            services.AddOptions<TableSessionReviewOptions>()
                .Configure<IConfiguration>((options, configuration) => configuration.GetSection(TableSessionReviewOptions.SectionName).Bind(options))
                .Validate(options => options.MaxContinuationHours is > 0 and <= 24 && options.MaxReasonLength is > 0 and <= 500,
                    "Table session review limits are outside supported ranges.").ValidateOnStart();
            services.AddScoped<IOrderService, OrderManager>();
            services.AddScoped<IWorkspaceOrderService, WorkspaceOrderManager>();
            services.AddScoped<ICustomerOrderSubmissionService, OrderManager>();
            services.AddScoped<IOrderCancellationService, OrderCancellationManager>();
            services.AddScoped<IOrderItemCancellationService, OrderItemCancellationManager>();
        services.AddScoped<IOrderCancellationRequestService, OrderCancellationRequestManager>();
        services.AddScoped<IOrderStockReturnService, OrderStockReturnManager>();
            services.AddScoped<Services.Dashboard.Abstract.IDashboardService, Services.Dashboard.Concrete.DashboardManager>();
            services.AddScoped<Services.Dashboard.Abstract.IDashboardReportService, Services.Dashboard.Concrete.DashboardReportManager>();
            services.AddOptions<PaymentOptions>()
                .Configure<IConfiguration>((options, configuration) => configuration.GetSection(PaymentOptions.SectionName).Bind(options))
                .Validate(options => options.Mode is "Disabled" or "Simulation", "Payments:Mode must be Disabled or Simulation.")
                .ValidateOnStart();
            services.AddScoped<PaymentRuntime>();
            services.AddScoped<IProviderPaymentService, ProviderPaymentManager>();
            services.AddScoped<ITableSessionBillingService, TableSessionBillingManager>();
            services.AddScoped<IManualSettlementService, ManualSettlementManager>();
            services.AddScoped<IOrderRefundService, OrderRefundManager>();
            services.AddScoped<IClosedSaleCorrectionService, ClosedSaleCorrectionManager>();
            services.AddScoped<IKitchenOrderService, KitchenOrderManager>();
            services.AddScoped<IOrderStockService, OrderStockManager>();
            services.AddScoped<ICustomerOrderTrackingService, CustomerOrderTrackingManager>();
            services.AddOptions<OrderCreationOptions>()
                .Configure<IConfiguration>((options, configuration) =>
                    configuration.GetSection(OrderCreationOptions.SectionName).Bind(options))
                .Validate(options => options.MaxLines is > 0 and <= 1000 &&
                    options.MaxQuantityPerItem is > 0 and <= 10000 && options.MaxNoteLength is > 0 and <= 4000 &&
                    options.MaxLineNoteLength is > 0 and <= 4000, "Order creation limits are outside supported ranges.")
                .ValidateOnStart();
            services.AddScoped<ICategoryService, CategoryManager>();
            services.AddScoped<IItemService, ItemManager>();
            services.AddScoped<IFileAccessUrlService, FileAccessUrlService>();
            services.AddScoped<IFileAccessPolicy, FileAccessPolicy>();
            services.AddSingleton<IImageProcessingService, ImageProcessingManager>();
            services.AddSingleton<IFloorPlanImageService>(sp => (ImageProcessingManager)sp.GetRequiredService<IImageProcessingService>());
            services.AddScoped<Services.FloorPlans.FloorPlanAccess>();
            services.AddScoped<Services.FloorPlans.FloorPlanManager>();
            services.AddScoped<Services.Packages.RestaurantPackageCatalog>();
            services.AddScoped<Services.Packages.RestaurantPackageAccess>();
            services.AddScoped<Services.Packages.IPackageReportPeriodAccess, Services.Packages.PackageReportPeriodAccess>();
            services.AddSingleton<IPanoramaImageService>(provider => (IPanoramaImageService)provider.GetRequiredService<IImageProcessingService>());
            services.AddScoped<Services.TablePanoramas.ITablePanoramaAccess, Services.TablePanoramas.TablePanoramaAccess>();
            services.AddScoped<Services.TablePanoramas.TablePanoramaMedia>();
            services.AddScoped<Services.TablePanoramas.ITablePanoramaService, Services.TablePanoramas.TablePanoramaManager>();
            services.AddScoped<IGeocodingService, GeoapifyGeocodingService>();
            services.AddScoped<IWorkflowActionService, WorkflowActionManager>();
            services.AddScoped<INotificationService, NotificationManager>();
            services.AddScoped<IOutboxAdminService, OutboxAdminManager>();
            services.AddScoped<IInventoryItemService, InventoryItemManager>();
            services.AddScoped<IInventoryMovementService, InventoryMovementManager>();
            services.AddScoped<IInventoryLowStockNotifier, InventoryLowStockNotifier>();
            services.AddScoped<IRecipeService, RecipeManager>();
            services.AddScoped<IReservationService,ReservationManager>();
            services.AddScoped<IReservationPreselectionService, ReservationPreselectionManager>();
            services.AddScoped<ReservationSelectionAccess>();
            services.AddScoped<ReservationProductOfferAccess>();
            services.AddScoped<ReservationProductOfferTerms>();
            services.AddScoped<IReservationProductOfferService, ReservationProductOfferManager>();
            services.AddScoped<IReservationOrderConversionService, ReservationOrderConversionManager>();
            services.AddScoped<ReservationSelectionManager>();
            services.AddScoped<IReservationSelectionService>(provider => provider.GetRequiredService<ReservationSelectionManager>());
            services.AddScoped<IReservationSelectionWriter>(provider => provider.GetRequiredService<ReservationSelectionManager>());
            services.AddScoped<IReservationArrivalService, ReservationArrivalManager>();
            services.AddSingleton(TimeProvider.System);
            services.AddOptions<ReservationTimingOptions>()
                .Configure<IConfiguration>((options, configuration) =>
                    configuration.GetSection(ReservationTimingOptions.SectionName).Bind(options))
                .Validate(options => options.MaximumLateArrivalMinutes is > 0 and <= 180 &&
                    options.ArrivalDecisionMinutes is > 0 and <= 10 &&
                    options.ArrivalChoiceStepMinutes is > 0 and <= 15 &&
                    options.CancellationGraceMinutes is >= 0 and <= 30 &&
                    options.WaitingEscalationMinutes is > 0 and <= 120,
                    "Reservation timing settings are outside the supported limits.")
                .ValidateOnStart();
            services.AddScoped<IReservationRefundNotifier, ReservationRefundNotifier>();
            services.AddScoped<IReservationRefundService, ReservationRefundManager>();

            return services;
        }
    }
}
