using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Seeders
{
    public static class RolePermissionSeeder
    {
        /// <summary>Standart rol hüquqlarını qurur; qlobal görünüş, tərcümə, elan, mobil yayım və rəy moderasiyası yalnız platforma admininə verilir.</summary>
        public static void Seed(ModelBuilder modelBuilder)
        {
            var rolePermissions = new List<RolePermission>();


            // Customer
            AddPermissions(rolePermissions, RoleCode.Customer, new[]
            {
                PermissionCode.ViewRestaurantInfo
            });
            // Admin
            AddPermissions(rolePermissions, RoleCode.SuperAdmin, new[]
            {
                PermissionCode.ManageStaff,
                PermissionCode.ManageUsers,
                PermissionCode.ManageRestaurants,
                PermissionCode.EditRestaurantInfo,
                PermissionCode.ManageCatalog,
                PermissionCode.ManageTables,
                PermissionCode.ManageReservations,
                PermissionCode.ManageOrders,
                PermissionCode.ManagePayments,
                PermissionCode.ViewReports,
                PermissionCode.ViewAuditLogs,
                PermissionCode.ViewRestaurantInfo,
                PermissionCode.ManageRestaurantContracts,
                PermissionCode.ViewRestaurantContracts,
                PermissionCode.ViewInventory,
                PermissionCode.ManageInventory,
                PermissionCode.ViewRecipes,
                PermissionCode.ManageRecipes,
                PermissionCode.AssignRoles,
                PermissionCode.ManageSiteAppearance,
                PermissionCode.ManageTranslations,
                PermissionCode.ManageProductAnnouncements,
                PermissionCode.ManageMobileApp,
                PermissionCode.ModerateRestaurantReviews,
                PermissionCode.ManagePlatformFeedback,
                PermissionCode.ManageTablePanoramas,
            });

            //Owner
            // Manager
            AddPermissions(rolePermissions, RoleCode.Owner, new[]
            {
                PermissionCode.ManageStaff,
                PermissionCode.EditRestaurantInfo,
                PermissionCode.ManageReservations,
                PermissionCode.ViewReports,
                PermissionCode.ViewRestaurantInfo,
                PermissionCode.ViewRestaurantContracts,
                PermissionCode.ViewInventory,
                PermissionCode.ViewRecipes,
                PermissionCode.RecordReservationArrival

            });
            // Manager
            AddPermissions(rolePermissions, RoleCode.Manager, new[]
            {
                PermissionCode.ManageStaff,
                PermissionCode.EditRestaurantInfo,
                PermissionCode.ManageCatalog,
                PermissionCode.ManageTables,
                PermissionCode.ManageReservations,
                PermissionCode.ManageOrders,
                PermissionCode.ManagePayments,
                PermissionCode.ViewReports,
                PermissionCode.ViewRestaurantInfo,
                PermissionCode.ManageCustomerFeedback,
                PermissionCode.ViewRestaurantContracts,
                PermissionCode.ViewInventory,
                PermissionCode.ManageInventory,
                PermissionCode.ViewRecipes,
                PermissionCode.ManageRecipes,
                PermissionCode.RecordReservationArrival

            });

            // Waiter
            AddPermissions(rolePermissions, RoleCode.Waiter, new[]
            {
                PermissionCode.ViewRestaurantInfo,
                PermissionCode.ViewAssignedReservations,
                PermissionCode.ManageOrders,
                PermissionCode.ManagePayments,
                PermissionCode.ViewOwnWallet,
                PermissionCode.RecordReservationArrival,
                PermissionCode.SeatReservationGuest
            });

            // Kitchen
            AddPermissions(rolePermissions, RoleCode.Kitchen, new[]
            {
                PermissionCode.ViewRestaurantInfo,
                PermissionCode.ManageKitchenOrders,
                PermissionCode.ViewInventory,
                PermissionCode.ViewRecipes,
                PermissionCode.ManageRecipes
            });

            modelBuilder.Entity<RolePermission>().HasData(rolePermissions);
        }

        private static void AddPermissions(
            List<RolePermission> rolePermissions,
            RoleCode role,
            IEnumerable<PermissionCode> permissions)
        {
            foreach (var permission in permissions)
            {
                rolePermissions.Add(new RolePermission
                {
                    RoleId = (int)role,
                    PermissionId = (int)permission
                });
            }
        }
    }
}
