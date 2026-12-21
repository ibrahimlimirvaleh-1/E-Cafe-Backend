using System.ComponentModel;

namespace ECafe.Domain.Enums
{
    public enum PermissionCode
    {
        [Description("İstifadəçiləri idarə etmək")]
        ManageUsers = 1,

        [Description("İşçiləri idarə etmək")]
        ManageStaff,

        [Description("Rolları təyin etmək")]
        AssignRoles,

        [Description("Restoranları idarə etmək")]
        ManageRestaurants,

        [Description("Kateqoriyaları və məhsulları idarə etmək")]
        ManageCatalog,

        [Description("Stolları idarə etmək")]
        ManageTables,

        [Description("Rezervasiyaları idarə etmək")]
        ManageReservations,

        [Description("Təyin olunmuş rezervasiyalara baxmaq")]
        ViewAssignedReservations,

        [Description("Sifarişləri idarə etmək")]
        ManageOrders,

        [Description("Ödənişləri idarə etmək")]
        ManagePayments,

        [Description("Rəyləri idarə etmək")]
        ManageReviews,

        [Description("Balansa nəzarət etmək")]
        ManageWallet,

        [Description("Öz balansına baxmaq")]
        ViewOwnWallet,

        [Description("Çıxarış sorğularını idarə etmək")]
        [Obsolete("Withdrawal requests are no longer part of the wallet flow.")]
        ManageWithdrawRequests,

        [Description("Hesabatlara baxmaq")]
        ViewReports,

        [Description("Dashboard-a baxmaq")]
        ViewDashboard,

        [Description("Audit qeydlərinə baxmaq")]
        ViewAuditLogs,

        [Description("Restoran məlumatlarını görmək")]
        ViewRestaurantInfo,

        [Description("Mətbəx sifariş statuslarını idarə etmək")]
        ManageKitchenOrders,

        [Description("Restoran müqavilələrini idarə etmək")]
        ManageRestaurantContracts,

        [Description("Restoran müqavilələrinə baxmaq")]
        ViewRestaurantContracts,

        [Description("Stoka baxmaq")]
        ViewInventory,

        [Description("Stoku idarə etmək")]
        ManageInventory,

        [Description("Reseptlərə baxmaq")]
        ViewRecipes,

        [Description("Reseptləri idarə etmək")]
        ManageRecipes,

        [Description("Restoran məlumatlarını redaktə etmək")]
        EditRestaurantInfo,

        [Description("Rezervasiya müştərisinin gəlişini qeyd etmək")]
        RecordReservationArrival,

        [Description("Rezervasiya müştərisini masaya əyləşdirmək")]
        SeatReservationGuest,

        [Description("Saytın görünüşünü idarə etmək")]
        ManageSiteAppearance = 29,

        [Description("Platforma tərcümələrini idarə etmək")]
        ManageTranslations = 30,

        [Description("Platforma elanlarını idarə etmək")]
        ManageProductAnnouncements = 31,

        [Description("Mobil tətbiqin yayımını idarə etmək")]
        ManageMobileApp = 32,

        [Description("Restoran rəylərini moderasiya etmək")]
        ModerateRestaurantReviews = 33,

        [Description("Restoranın məxfi müştəri müraciətlərini idarə etmək")]
        ManageCustomerFeedback = 34,

        [Description("ECafe dəstəyini və restoran müraciətlərinə nəzarət baxışını idarə etmək")]
        ManagePlatformFeedback = 35,

        [Description("Masa panoramalarını idarə etmək")]
        ManageTablePanoramas = 36
    }
}
