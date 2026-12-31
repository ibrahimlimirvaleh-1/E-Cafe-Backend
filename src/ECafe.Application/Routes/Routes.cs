namespace ECafe.Application.Routes;

public static class Routes
{
    public static class Mfa
    {
        public const string Root = Base + "/user/mfa";
        public const string Verify = Root + "/verify";
        public const string Status = Root + "/status";
        public const string Enrollment = Root + "/enrollment";
        public const string ConfirmEnrollment = Enrollment + "/confirm";
        public const string RecoveryCodes = Root + "/recovery-codes";
        public const string Replacement = Root + "/replacement";
        public const string ConfirmReplacement = Replacement + "/confirm";
    }
    public static class Realtime
    {
        public const string UserEvents = "/hubs/user-events";
    }

    public static class Dashboard
    {
        public const string Platform = Base + "/dashboard/platform";
        public const string Owner = Base + "/dashboard/owner";
        public const string Manager = Base + "/dashboard/manager";
        public const string PlatformReports = Platform + "/reports";
        public const string OwnerReports = Owner + "/reports";
        public const string ManagerReports = Manager + "/reports";
        public const string PlatformReportExport = PlatformReports + "/export";
        public const string OwnerReportExport = OwnerReports + "/export";
        public const string ManagerReportExport = ManagerReports + "/export";
    }

    public static class Localization
    {
        public const string Languages = Base + "/localization/languages";
        public const string Dictionary = Base + "/localization/dictionaries/{language}";
        public const string Preference = Base + "/localization/preference";
        public const string Draft = Base + "/admin/localization/draft";
        public const string Publish = Base + "/admin/localization/publish";
        public const string Releases = Base + "/admin/localization/releases";
        public const string Rollback = Releases + "/{releaseId:int}/rollback";
    }
    public static class ContentLocalization
    {
        public const string Translations = Base + "/content/{entityType}/{id:int}/translations";
        public const string Translation = Translations + "/{languageCode}";
    }
    public static class Payment
    {
        public const string SessionBill = Base + "/table-sessions/{tableSessionId:int}/bill";
        public const string SessionBillCheckout = SessionBill + "/checkout";
        public const string SessionBillRefresh = SessionBill + "/payments/{paymentId:int}/refresh";
        public const string SessionBillTestOutcome = SessionBill + "/payments/{paymentId:int}/test-outcome";
        public const string Capabilities = Base + "/payments/capabilities";
        public const string Reservation = Base + "/reservations/{reservationId:int}/payment";
        public const string Authorize = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/payment/authorize";
        public const string Checkout = Reservation + "/checkout";
        public const string Refresh = Base + "/payments/{paymentId:int}/refresh";
        public const string TestOutcome = Base + "/payments/{paymentId:int}/test-outcome";
        public const string RefundTestOutcome = Base + "/refunds/{refundId:int}/test-outcome";
        public const string RefundRefresh = Base + "/refunds/{refundId:int}/refresh";
    }
    public static class RestaurantSchedule
    {
        private const string Collection = Base + "/restaurants/{restaurantId:int}/schedule-change";
        public const string Get = Collection;
        public const string CustomerOffer = Base + "/public/reservations/{reservationId:int}/schedule-offer";
    }
    public static class RestaurantScheduleFlow
    {
        public const string Propose = RestaurantSchedule.Get;
        public const string Apply = RestaurantSchedule.Get + "/apply";
        public const string Withdraw = RestaurantSchedule.Get + "/withdraw";
        public const string AcknowledgeSession = RestaurantSchedule.Get + "/sessions/{consentId:int}/response";
        public const string Respond = RestaurantSchedule.CustomerOffer + "/response";
    }
    private const string Root = "api";
    private const string Version = "v1";
    private const string Base = Root + "/" + Version;

    public static class TableSession
    {
        private const string Collection = Base + "/restaurants/{restaurantId:int}/table-sessions/mine";
        public const string GetMyOpenSessions = Collection;
        public const string GetMyReadyOrders = Collection + "/ready-orders";
        public const string GetMyOpenSession = Collection + "/{tableSessionId:int}";
        public const string CloseReviews = Base + "/restaurants/{restaurantId:int}/table-sessions/close-reviews";
        public const string WalkInTables = Base + "/restaurants/{restaurantId:int}/table-sessions/walk-in/tables";
    }

    public static class TableSessionFlow
    {
        public const string ContinueService = Base + "/restaurants/{restaurantId:int}/table-sessions/{tableSessionId:int}/continue-service";
        public const string CompleteOwnReservation = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/complete-service";
        public const string OpenWalkIn = Base + "/restaurants/{restaurantId:int}/table-sessions/walk-in";
        public const string CompleteWalkIn = Base + "/restaurants/{restaurantId:int}/table-sessions/{tableSessionId:int}/complete-walk-in";
        public const string CompleteWalkInForRestaurant = Base + "/restaurants/{restaurantId:int}/table-sessions/{tableSessionId:int}/complete-walk-in-for-restaurant";
    }

    public static class Order
    {
        private const string Collection = Base + "/restaurants/{restaurantId:int}/table-sessions/{tableSessionId:int}/orders";
        public const string Create = Collection;
        public const string GetForSession = Collection;
        public const string GetById = Collection + "/{orderId:int}";
    }

    public static class WorkspaceOrder
    {
        public const string Restaurants = Base + "/orders/workspace/restaurants";
        public const string List = Base + "/restaurants/{restaurantId:int}/orders/workspace";
        public const string Sources = List + "/sources";
        public const string Detail = List + "/{orderId:int}";
    }

    public static class CustomerOrder
    {
        private const string Collection = Base + "/public/table-sessions";
        public const string GetMySessions = Collection + "/my";
        public const string GetSession = Collection + "/{tableSessionId:int}";
        public const string GetOrders = GetSession + "/orders";
        public const string Create = GetOrders;
        public const string GetOrder = GetOrders + "/{orderId:int}";
        public const string Cancel = GetOrder + "/cancel";
        public const string CancelItems = GetOrder + "/cancel-items";
        public const string RequestCancellation = GetOrder + "/cancellation-request";
    }

    public static class OrderFlow
    {
        public const string SendToKitchen = Order.GetById + "/send-to-kitchen";
        public const string MarkServed = Order.GetById + "/serve";
        public const string MarkReadyByWaiter = Order.GetById + "/ready";
        public const string Cancel = Order.GetById + "/cancel";
        public const string CancelItems = Order.GetById + "/cancel-items";
        public const string RequestCancellation = Order.GetById + "/cancellation-request";
        public const string ForwardCancellation = RequestCancellation + "/forward";
    }

    public static class Kitchen
    {
        public const string GetOrders = Base + "/restaurants/{restaurantId:int}/kitchen/orders";
    }

    public static class KitchenFlow
    {
        private const string Order = Kitchen.GetOrders + "/{orderId:int}";
        public const string Accept = Order + "/accept";
        public const string StartPreparing = Order + "/start";
        public const string MarkReady = Order + "/ready";
        public const string CancellationRequest = Order + "/cancellation-request";
        public const string DecideCancellation = CancellationRequest + "/decision";
        public const string StockReturnPreview = CancellationRequest + "/stock-return";
    }

    public static class AuditLog
    {
        public const string GetRestaurantTimeline = Base + "/restaurants/{restaurantId}/audit-logs";
    }

    public static class MobileAuth
    {
        private const string Collection = Base + "/mobile/auth";
        public const string Login = Collection + "/login";
        public const string Refresh = Collection + "/refresh";
        public const string Logout = Collection + "/logout";
        public const string LoginPath = "/" + Login;
        public const string RefreshPath = "/" + Refresh;
        public const string LogoutPath = "/" + Logout;
    }

    public static class Auth
    {
        public const string CookiePath = "/" + Base + "/user";
        public const string RefreshPath = "/" + Refresh;
        public const string Login = Base + "/user/login";
        public const string Register = Base + "/user/register";
        public const string SetPassword = Base + "/user/set-password";
        public const string ForgotPassword = Base + "/user/forgot-password";
        public const string ResetPassword = Base + "/user/reset-password";
        public const string Refresh = Base + "/user/refresh";
        public const string Logout = Base + "/user/logout";
        public const string LogoutAll = Base + "/user/logout-all";
    }

    public static class Category
    {
        public const string GetAll = Base + "/category/{restaurantId}";
        public const string Create = Base + "/restaurants/{restaurantId}/categories";
        public const string Update = Base + "/restaurants/{restaurantId}/categories/{categoryId}";
        public const string Activate = Base + "/restaurants/{restaurantId}/categories/{categoryId}/activate";
        public const string Deactivate = Base + "/restaurants/{restaurantId}/categories/{categoryId}/deactivate";
        public const string Delete = Base + "/restaurants/{restaurantId}/categories/{categoryId}";
    }

    public static class DeveloperNotificationTest
    {
        public const string SendEmail = Base + "/developer/test/email";
    }

    public static class File
    {
        public const string Upload = Base + "/file/upload";
        public const string Delete = Base + "/file/{fileId:int}";
        public const string GetById = Base + "/file/{fileId:int}";
        public const string View = Base + "/files/{fileId:int}/view";
        public const string Download = Base + "/files/{fileId:int}/download";
        public const string GetFile = Base + "/file/getFile";
    }

    public static class Inventory
    {
        public const string GetAll = Base + "/restaurants/{restaurantId}/inventory";
        public const string Create = Base + "/restaurants/{restaurantId}/inventory";
        public const string GetById = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}";
        public const string Update = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}";
        public const string Activate = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}/activate";
        public const string Deactivate = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}/deactivate";
        public const string Delete = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}";
        public const string CreateMovement = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}/movements";
        public const string GetMovementHistory = Base + "/restaurants/{restaurantId}/inventory/{inventoryItemId}/movements";
    }

    public static class Item
    {
        public const string Create = Base + "/restaurants/{restaurantId}/items";
        public const string Update = Base + "/restaurants/{restaurantId}/items/{itemId}";
        public const string Deactivate = Base + "/restaurants/{restaurantId}/items/{itemId}/deactivate";
        public const string Delete = Base + "/restaurants/{restaurantId}/items/{itemId}";
        public const string GetAll = Base + "/items/getAll";
    }

    public static class Lookup
    {
        public const string GetRoles = Base + "/lookups/roles";
        public const string GetItemStatuses = Base + "/lookups/item-statuses";
        public const string GetContractStatuses = Base + "/lookups/contract-statuses";
        public const string GetPaymentPolicies = Base + "/lookups/payment-policies";
        public const string GetUnits = Base + "/lookups/units";
        public const string GetAuditActionsLegacy = Base + "/lookups/actions";
        public const string GetAuditActions = Base + "/lookups/audit-actions";
        public const string GetInventoryMovementTypes = Base + "/lookups/inventory-movement-types";
        public const string GetInventoryMovementTypesLegacy = Base + "/lookups/getInventoryMovementTypes";
        public const string GetOutboxStatuses = Base + "/lookups/outbox-statuses";
        public const string GetNotificationChannels = Base + "/lookups/notification-channels";
    }

    public static class Notification
    {
        public const string GetMine = Base + "/notifications";
        public const string GetMinePaged = Base + "/notifications/paged";
        public const string GetUnreadCount = Base + "/notifications/unread-count";
        public const string MarkAsRead = Base + "/notifications/{notificationId:int}/read";
        public const string MarkAllAsRead = Base + "/notifications/read-all";
    }

    public static class Outbox
    {
        public const string GetMessages = Base + "/admin/outbox/messages";
        public const string GetMessage = Base + "/admin/outbox/messages/{id:guid}";
        public const string Retry = Base + "/admin/outbox/messages/{id:guid}/retry";
    }

    public static class PublicRestaurant
    {
        public const string GetRestaurants = Base + "/public/restaurants";
        public const string GetGroups = GetRestaurants + "/groups";
        public const string GetRestaurant = Base + "/public/restaurants/{restaurantId}";
        public const string GetMenu = Base + "/public/restaurants/{restaurantId}/menu";
        public const string GetStaff = Base + "/public/restaurants/{restaurantId}/staff";
        public const string GetTables = Base + "/public/restaurants/{restaurantId}/tables";
        public const string CheckTableAvailability = Base + "/public/restaurants/{restaurantId}/tables/availability";
        public const string GetAvailableTables = Base + "/public/restaurants/{restaurantId}/tables/available";
    }

    public static class Recipe
    {
        public const string GetByItem = Base + "/restaurants/{restaurantId}/items/{itemId}/recipes";
        public const string Create = Base + "/restaurants/{restaurantId}/items/{itemId}/recipes";
        public const string Update = Base + "/restaurants/{restaurantId}/items/{itemId}/recipes/{recipeId}";
        public const string Activate = Base + "/restaurants/{restaurantId}/items/{itemId}/recipes/{recipeId}/activate";
        public const string Deactivate = Base + "/restaurants/{restaurantId}/items/{itemId}/recipes/{recipeId}/deactivate";
        public const string Delete = Base + "/restaurants/{restaurantId}/items/{itemId}/recipes/{recipeId}";
    }

    public static class ReservationArrival
    {
        public const string Get = Base + "/public/reservations/{reservationId:int}/late-arrival";
    }

    public static class MobileApp
    {
        public const string CustomerAccess = Base + "/mobile/customer-access";
        public const string CustomerRelease = Base + "/mobile/customer/release";
        public const string CustomerDownload = Base + "/mobile/customer/download";
        public const string PublicRelease = Base + "/public/mobile-app/release";
        public const string PublicRestaurantRelease = Base + "/public/restaurants/{restaurantId:int}/mobile-app/release";
        public const string StaffRestaurantAccess = Base + "/restaurants/{restaurantId:int}/mobile-app/access";
        public const string StaffRestaurantRelease = Base + "/restaurants/{restaurantId:int}/mobile-app/release";
        public const string StaffRestaurantDownload = Base + "/restaurants/{restaurantId:int}/mobile-app/download";
        public const string RestaurantModule = Base + "/admin/restaurants/{restaurantId:int}/mobile-module";
        public const string Publication = Base + "/admin/mobile-app/publication";
        public const string PushInstallation = Base + "/mobile/push/installations/{installationId:guid}";
    }

    public static class ReservationArrivalFlow
    {
        public const string Offer = Base + "/public/reservations/{reservationId:int}/late-arrival/offers";
        public const string Accept = Base + "/public/reservations/{reservationId:int}/late-arrival/accept";
    }

    public static class Reservation
    {
        public const string GetMy = Base + "/public/reservations/my";
        public const string GetById = Base + "/public/reservations/{reservationId:int}";
        public const string GetHistory = Base + "/public/reservations/{reservationId:int}/history";
        public const string Create = Base + "/restaurants/{restaurantId:int}/reservations";
    }

    public static class ReservationFlow
    {
        public const string SubmitPaymentProof = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/payment-proofs";
        public const string Cancel = Base + "/public/reservations/{reservationId:int}/cancel";
        public const string WaiveDeposit = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/deposit-waiver";
        public const string SendPaymentInstruction = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/payment-instructions";
        public const string ApprovePaymentProof = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/payment-proofs/approve";
        public const string RejectPaymentProof = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/payment-proofs/reject";
        public const string CheckIn = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/check-in";
        public const string MarkArrived = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/arrival";
        public const string RecordDeparture = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/departure";
        public const string ChangeTable = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/table-change";
        public const string Complete = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/complete";
        public const string CancelForRestaurant = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/cancel";
    }

    public static class ReservationRefund
    {
        public const string GetRefund = Base + "/public/reservations/{reservationId:int}/refund";
        public const string GetRestaurantRefund = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/refund";
        public const string GetRefundPayoutDetails = Base + "/restaurants/{restaurantId:int}/refunds/{refundId:int}/payout-details";
    }

    public static class ReservationRefundFlow
    {
        public const string RequestRefund = Base + "/public/reservations/{reservationId:int}/refunds";
        public const string SubmitRefundPayoutDetails = Base + "/public/refunds/{refundId:int}/payout-details";
        public const string ConfirmRefundTransfer = Base + "/public/refunds/{refundId:int}/transfers/confirm";
        public const string DisputeRefundTransfer = Base + "/public/refunds/{refundId:int}/transfers/dispute";
        public const string SubmitRefundTransfer = Base + "/restaurants/{restaurantId:int}/refunds/{refundId:int}/transfers";
    }

    public static class RestaurantContract
    {
        public const string Create = Base + "/admin/restaurants/{restaurantId}/contracts";
        public const string Quote = Create + "/quote";
        public const string Update = Base + "/admin/restaurants/{restaurantId}/contracts/{contractId}";
        public const string GetByRestaurant = Base + "/restaurants/{restaurantId}/contracts";
        public const string GetPagedByRestaurant = Base + "/restaurants/{restaurantId}/contracts/paged";
        public const string GetActive = Base + "/restaurants/{restaurantId}/contracts/active";
        public const string GetActions = Base + "/restaurants/{restaurantId}/contracts/{contractId}/actions";
    }

    public static class RestaurantContractFlow
    {
        public const string SendForSignature = Base + "/admin/restaurants/{restaurantId}/contracts/{contractId}/send-for-signature";
        public const string Approve = Base + "/restaurants/{restaurantId}/contracts/{contractId}/approve";
        public const string Activate = Base + "/admin/restaurants/{restaurantId}/contracts/{contractId}/activate";
        public const string Terminate = Base + "/admin/restaurants/{restaurantId}/contracts/{contractId}/terminate";
    }

    public static class Restaurant
    {
        public const string RegisterRestaurant = Base + "/admin/restaurants";
        public const string UpdateRestaurant = Base + "/admin/restaurants/{restaurantId:int}";
        public const string SetDepositRule = Base + "/admin/restaurants/{restaurantId:int}/deposit-rules/{reservationDate}";
        public const string RemoveDepositRule = Base + "/admin/restaurants/{restaurantId:int}/deposit-rules/{reservationDate}";
        public const string DeactivateRestaurant = Base + "/admin/restaurants/{id}/deactivate";
        public const string GetAllRestaurants = Base + "/restaurants/getAll";
        public const string GetByIdRestaurant = Base + "/restaurant/getById/{id}";
        public const string GeocodeAddress = Base + "/admin/restaurants/geocode";
    }

    public static class RestaurantGroup
    {
        public const string GetAll = Base + "/restaurant-groups";
        public const string Create = Base + "/restaurant-groups";
    }

    public static class RestaurantReservation
    {
        public const string GetList = Base + "/restaurants/{restaurantId:int}/reservations";
        public const string GetService = Base + "/restaurants/{restaurantId:int}/reservations/service";
        public const string GetById = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}";
        public const string GetHistory = Base + "/restaurants/{restaurantId:int}/reservations/{reservationId:int}/history";
    }

    public static class Table
    {
        public const string CreateTable = Base + "/restaurants/{restaurantId}/tables";
        public const string GetByRestaurant = Base + "/restaurants/{restaurantId}/tables";
        public const string UpdateTable = Base + "/restaurants/{restaurantId}/tables/{tableId}";
        public const string ActivateTable = Base + "/restaurants/{restaurantId}/tables/{tableId}/activate";
        public const string DeactivateTable = Base + "/restaurants/{restaurantId}/tables/{tableId}/deactivate";
        public const string CopyTable = Base + "/restaurants/{restaurantId}/tables/{tableId}/copy";
        public const string DeleteTable = Base + "/restaurants/{restaurantId}/tables/{tableId}";
    }

    public static class User
    {
        public const string Create = Base + "/users";
        public const string Delete = Base + "/users/{userId:int}";
        public const string ActivateStaff = Base + "/restaurants/{restaurantId:int}/staff/{staffId:int}/activate";
        public const string DeactivateStaff = Base + "/restaurants/{restaurantId:int}/staff/{staffId:int}/deactivate";
        public const string UpdateStaff = Base + "/restaurants/{restaurantId:int}/staff/{staffId:int}";
        public const string UpdateRole = Base + "/users/{userId:int}/role";
        public const string GetAll = Base + "/admin/users";
        public const string GetStaff = Base + "/staff/{restaurantId}";
        public const string GetProfile = Base + "/profile";
        public const string UpdateProfile = Base + "/profile";
        public const string RequestEmailChange = Base + "/profile/email-change/request";
        public const string ConfirmEmailChange = Base + "/profile/email-change/confirm";
        public const string AccountDeletion = Base + "/profile/account-deletion";
        public const string GetStaffDetail = Base + "/staff/{restaurantId}/detail/{staffId}";
    }

    public static class UserSession
    {
        public const string GetMySessions = Base + "/user/sessions";
        public const string RevokeSession = Base + "/user/sessions/{sessionId}";
    }

    public static class Workflow
    {
        public const string GetActions = Base + "/workflows/{flowCode}/actions";
    }

    public static class ProductAnnouncements
    {
        public const string Pending = Base + "/announcements/pending";
        public const string Image = Base + "/announcements/{id:int}/image";
        public const string AdminImage = Base + "/admin/announcements/{id:int}/image";
        public const string Acknowledge = Base + "/announcements/{id:int}/acknowledge";
        public const string AdminList = Base + "/admin/announcements";
        public const string Destinations = Base + "/admin/announcements/destinations";
        public const string Capabilities = Base + "/admin/announcements/capabilities";
        public const string Restaurants = Base + "/admin/announcements/restaurants";
        public const string Restaurant = Restaurants + "/{restaurantId:int}";
        public const string AdminItem = Base + "/admin/announcements/{id:int}";
        public const string Publish = Base + "/admin/announcements/{id:int}/publish";
        public const string Unpublish = Base + "/admin/announcements/{id:int}/unpublish";
    }
}
