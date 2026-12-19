using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task AnnouncementTargetedCustomersNeedNoRestaurantHistoryAndStaffCustomerAccountsStillReceive()
    {
        await using var fixture = await Database.CreateAsync();
        int id;
        await using (var db = fixture.Context())
        {
            db.Restaurants.Add(new Restaurant { Id = 2002, Name = "No customer relationship", Location = "Baku", Phone = "2002", IsActive = true });
            var row = InternalAnnouncement(5, 2002);
            db.ProductAnnouncements.Add(row);
            await db.SaveChangesAsync();
            id = row.Id;
            Assert.False(await db.UserRestaurants.AnyAsync(value => value.RestaurantId == 2002));
            Assert.Empty(await db.Reservations.ToListAsync());
        }
        await using (var db = fixture.Context())
        {
            var card = Assert.Single((await Announcements(db).PendingAsync(default)).Items);
            Assert.Equal(id, card.Id);
            Assert.Equal(2002, card.RestaurantId);
            Assert.Equal("/restaurants/2002#reviews", card.TargetPath);
            var assignment = await db.UserRestaurants.SingleAsync();
            assignment.IsActive = true;
            assignment.RoleId = (int)RoleCode.Manager;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.Context())
        {
            Assert.Single((await Announcements(db).PendingAsync(default)).Items);
            await Announcements(db).AcknowledgeAsync(id, new(1), default);
        }
        await using var read = fixture.Context();
        Assert.Empty((await Announcements(read).PendingAsync(default)).Items);
        Assert.Single(await read.ProductAnnouncementReceipts.ToListAsync());
    }

    [StockPostgresTheory]
    [InlineData(RoleCode.Owner)]
    [InlineData(RoleCode.Manager)]
    [InlineData(RoleCode.Waiter)]
    [InlineData(RoleCode.Kitchen)]
    public async Task AnnouncementStaffTargetingFiltersBeforeBatchAndAckUsesSameLiveScope(RoleCode role)
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, role);
        int foreignId;
        int ownId;
        await using (var db = fixture.Context())
        {
            db.Restaurants.Add(new Restaurant { Id = 2002, Name = "Foreign", Location = "Baku", Phone = "2002", IsActive = true });
            var own = InternalAnnouncement((int)role, 1001);
            var global = InternalAnnouncement((int)role, null);
            db.ProductAnnouncements.AddRange(own, global);
            await db.SaveChangesAsync();
            ownId = own.Id;
            var foreign = Enumerable.Range(0, 8).Select(_ => InternalAnnouncement((int)role, 2002)).ToArray();
            db.ProductAnnouncements.AddRange(foreign);
            await db.SaveChangesAsync();
            foreignId = foreign[0].Id;
        }
        await using (var db = fixture.Context())
        {
            var service = Announcements(db, role, role, 1001);
            var batch = await service.PendingAsync(default);
            Assert.Equal(2, batch.Items.Count);
            Assert.False(batch.HasMore);
            Assert.Contains(batch.Items, row => row.Id == ownId);
            await Assert.ThrowsAsync<NotFoundException>(() => service.AcknowledgeAsync(foreignId, new(1), default));
        }
        await using (var db = fixture.Context())
            await Announcements(db, role, role, 1001).AcknowledgeAsync(ownId, new(1), default);
        await using (var db = fixture.Context())
        {
            var assignment = await db.UserRestaurants.SingleAsync();
            assignment.IsActive = false;
            await db.SaveChangesAsync();
        }
        await using var revoked = fixture.Context();
        await Assert.ThrowsAsync<UnauthorizedException>(() => Announcements(revoked, role, role, 1001).PendingAsync(default));
    }

    [StockPostgresFact]
    public async Task AnnouncementAdminWritesValidateScopePathRolesAndPreserveVersionedHistory()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        int id;
        await using (var db = fixture.Context())
        {
            var service = Announcements(db, RoleCode.SuperAdmin);
            var request = AnnouncementDraft() with { Destination = ProductAnnouncementPolicy.InternalLink,
                RoleIds = [1, 2, 3, 4, 5, 6], RestaurantId = 1001, TargetPath = "/restaurants/1001#reviews" };
            var capabilities = await service.CapabilitiesAsync(default);
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, capabilities.RoleIds);
            Assert.Equal(2048, capabilities.MaximumTargetPathLength);
            await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request with { TargetPath = "//evil.test" }, default));
            await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request with { RestaurantId = 9999 }, default));
            await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request with { RestaurantId = 0 }, default));
            await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request with { RoleIds = [5, 5] }, default));
            await Assert.ThrowsAsync<BadRequestException>(() => service.CreateAsync(request with { RoleIds = [7] }, default));
            var saved = await service.CreateAsync(request, default);
            Assert.Equal(request.TargetPath, saved.TargetPath);
            Assert.Equal(1001, saved.RestaurantId);
            id = saved.Id;
            await service.SetPublishedAsync(id, new(1), true, default);
            Assert.Single((await service.PendingAsync(default)).Items);
            await service.AcknowledgeAsync(id, new(1), default);
            await service.SetPublishedAsync(id, new(1), false, default);
            var updated = await service.UpdateAsync(id, request with { ExpectedVersion = 1, TargetPath = "/new-feature", RestaurantId = null }, default);
            Assert.Equal(2, updated.Version);
            await service.SetPublishedAsync(id, new(2), true, default);
            Assert.Equal(2, Assert.Single((await service.PendingAsync(default)).Items).Version);
        }
        await using var verify = fixture.Context();
        Assert.Equal(1, (await verify.ProductAnnouncementReceipts.SingleAsync()).Version);
        Assert.False(verify.Database.HasPendingModelChanges());
    }

    [StockPostgresFact]
    public async Task AnnouncementRestaurantLookupIsBoundedAuthoritativeAndAdminOnly()
    {
        await using var fixture = await Database.CreateAsync();
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        await using (var db = fixture.Context())
        {
            db.Restaurants.AddRange(Enumerable.Range(2000, 32).Select(id => new Restaurant
                { Id = id, Name = "Picker " + id, Location = "Baku", Phone = id.ToString(), IsActive = id != 2000 }));
            await db.SaveChangesAsync();
            var service = Announcements(db, RoleCode.SuperAdmin);
            var page = await service.RestaurantsAsync("Picker", null, default);
            Assert.Equal(30, page.Items.Count);
            Assert.True(page.HasMore);
            Assert.Equal(2030, page.NextAfterId);
            var last = await service.RestaurantsAsync("Picker", page.NextAfterId, default);
            Assert.Equal(2031, Assert.Single(last.Items).Id);
            Assert.False(last.HasMore);
            Assert.Equal(2031, (await service.RestaurantAsync(2031, default)).Id);
            await Assert.ThrowsAsync<NotFoundException>(() => service.RestaurantAsync(2000, default));
            await Assert.ThrowsAsync<BadRequestException>(() => service.RestaurantsAsync(new string('x', 121), null, default));
            await Assert.ThrowsAsync<BadRequestException>(() => service.RestaurantsAsync(null, 0, default));
        }
        await AnnouncementRoleAsync(fixture, RoleCode.Customer);
        await using var customer = fixture.Context();
        await Assert.ThrowsAsync<ForbiddenException>(() => Announcements(customer).CapabilitiesAsync(default));
        await Assert.ThrowsAsync<ForbiddenException>(() => Announcements(customer).RestaurantsAsync(null, null, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => Announcements(customer).RestaurantAsync(1001, default));
    }

    [StockPostgresFact]
    public async Task AnnouncementInactiveTargetIsNotPendingOrAcknowledgableAndCannotBeRepublished()
    {
        await using var fixture = await Database.CreateAsync();
        int id;
        await using (var db = fixture.Context())
        {
            var row = InternalAnnouncement(5, 1001);
            db.ProductAnnouncements.Add(row);
            (await db.Restaurants.SingleAsync()).IsActive = false;
            await db.SaveChangesAsync();
            id = row.Id;
        }
        await using (var db = fixture.Context())
        {
            Assert.Empty((await Announcements(db).PendingAsync(default)).Items);
            await Assert.ThrowsAsync<NotFoundException>(() => Announcements(db).AcknowledgeAsync(id, new(1), default));
        }
        await AnnouncementRoleAsync(fixture, RoleCode.SuperAdmin);
        await using var admin = fixture.Context();
        await Assert.ThrowsAsync<BadRequestException>(() => Announcements(admin, RoleCode.SuperAdmin).SetPublishedAsync(id, new(1), true, default));
    }

    [StockPostgresFact]
    public async Task AnnouncementTargetMigrationPreservesLegacyReceiptsAndRefusesLossyRollback()
    {
        await using var fixture = await Database.CreateAsync();
        await using var db = fixture.Context();
        var row = AnnouncementEntity("CustomerOrders", 5);
        db.ProductAnnouncements.Add(row);
        await db.SaveChangesAsync();
        await Announcements(db).AcknowledgeAsync(row.Id, new(1), default);
        var migration = new AnnouncementRestaurantTargets();
        var sql = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in sql.Generate(migration.DownOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in sql.Generate(migration.UpOperations, db.Model)) await db.Database.ExecuteSqlRawAsync(command.CommandText);
        db.ChangeTracker.Clear();
        Assert.Null((await db.ProductAnnouncements.SingleAsync(value => value.Id == row.Id)).TargetPath);
        Assert.Single(await db.ProductAnnouncementReceipts.ToListAsync());
        var target = InternalAnnouncement(5, 1001);
        db.ProductAnnouncements.Add(target);
        await db.SaveChangesAsync();
        var guard = sql.Generate(migration.DownOperations, db.Model).First();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(guard.CommandText));
        Assert.Equal("/restaurants/2002#reviews", (await db.ProductAnnouncements.SingleAsync(value => value.Id == target.Id)).TargetPath);
    }

    /// <summary>Yalnız izolyasiya olunmuş bazada restoran aidiyyətli, dərc edilmiş yeni keçid elanı yaradır.</summary>
    private static ProductAnnouncement InternalAnnouncement(int role, int? restaurantId)
    {
        var row = AnnouncementEntity(ProductAnnouncementPolicy.InternalLink, role);
        row.RestaurantId = restaurantId;
        row.TargetPath = "/restaurants/2002#reviews";
        return row;
    }
}
