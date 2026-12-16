using System.Data;
using System.Security.Claims;
using AutoMapper;
using ECafe.Application.DTOs.File;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.AuditLog.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Moq;

namespace ECafe.Tests;

internal sealed class RestaurantCampaignFixture : IAsyncDisposable
{
    internal const int RestaurantId = 7101;
    internal const int UserId = 7101;
    internal ECafeDbContext Db { get; }
    internal DefaultHttpContext Http { get; } = new();
    internal Mock<IMinioService> Storage { get; } = new();
    internal RestaurantCampaignManager Service { get; }
    internal RestaurantCampaignAccess Access { get; }
    internal FileRepository Files { get; }

    /// <summary>Həqiqi repository, canlı icazə və audit xidmətini test bazasına bağlayır; yalnız xarici storage saxtadır.</summary>
    internal RestaurantCampaignFixture(ECafeDbContext? db = null, IAuditLogService? audit = null, IHttpContextAccessor? requestContext = null)
    {
        Db = db ?? new(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        SetPrincipal();
        var accessor = requestContext ?? new HttpContextAccessor { HttpContext = Http };
        var restaurants = new RestaurantRepository(Db);
        var realSessions = new UserRefreshTokenRepository(Db);
        IUserRefreshTokenRepository sessions = realSessions;
        if (!Db.Database.IsRelational())
        {
            var mock = new Mock<IUserRefreshTokenRepository>();
            mock.Setup(row => row.HasActiveUserSessionAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<DateTime>()))
                .Returns((int id, string device, DateTime now) => realSessions.HasActiveUserSessionAsync(id, device, now));
            sessions = mock.Object;
        }
        Access = new(restaurants, new UserRepository(Db), sessions, new BaseRepository<RolePermission>(Db), accessor, TimeProvider.System);
        Files = new(Db);
        audit ??= new AuditLogManager(accessor, Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            new BaseRepository<AuditLog>(Db), new BaseRepository<OutboxEvent>(Db));
        Storage.Setup(row => row.GetFileAsync(It.IsAny<string>())).ReturnsAsync(new GetFileResponse([1, 2, 3], "image/jpeg"));
        Storage.Setup(row => row.DeleteFileAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        Service = new(new BaseRepository<RestaurantCampaign>(Db), Access, restaurants, sessions, Files,
            new RestaurantCampaignTestTransactions(Db), audit, Storage.Object, TimeProvider.System,
            new ECafe.Infrastructure.Services.Campaigns.CampaignPublicationWriter(Db));
    }

    /// <summary>Sintetik hesabın seçilmiş menecer profilini yaradır; canlı JWT və konfiqurasiya istifadə olunmur.</summary>
    internal void SetPrincipal(int globalRole = 3, int selectedRole = 3, int selectedRestaurant = RestaurantId, int version = 1)
    {
        Http.User = new(new ClaimsIdentity([
            new(AuthenticationClaimTypes.UserId, UserId.ToString()), new(ClaimTypes.Role, globalRole.ToString()),
            new(AuthenticationClaimTypes.SessionVersion, version.ToString()), new(AuthenticationClaimTypes.SessionId, "campaign-test")], "test"));
        Http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = selectedRestaurant.ToString();
        Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = selectedRole.ToString();
    }

    /// <summary>Yalnız test bazasına iki restoran, öz menecer təyinatı və aktiv müqavilə əlavə edir.</summary>
    internal async Task SeedAsync()
    {
        if (!await Db.FileTypes.AnyAsync(row => row.Id == 8))
            Db.FileTypes.Add(new FileType { Id = 8, Name = "Test private upload", Code = "temporary_upload", IsPublic = false,
                AllowedExtensions = ".jpg,.jpeg,.png,.webp,.avif", AllowedMimeTypes = "image/jpeg,image/png,image/webp,image/avif", MaxSizeMb = 10 });
        foreach (var id in new[] { RestaurantId, RestaurantId + 1 })
            Db.Restaurants.Add(new Restaurant { Id = id, Name = "Campaign test " + id, Phone = "test-" + id, Location = "Synthetic", IsActive = true,
                Contracts = [new() { ContractNumber = "CMP-" + id, StatusId = StatusIds.Contract(ContractStatus.Active) }] });
        Db.Users.Add(new User { Id = UserId, Name = "Campaign", Surname = "Manager", Email = "campaign@example.test", Phone = "campaign-7101",
            Password = "synthetic", IsActive = true, RoleId = (int)RoleCode.Manager, SessionVersion = 1 });
        Db.UserRestaurants.Add(new UserRestaurant { UserId = UserId, RestaurantId = RestaurantId, RoleId = (int)RoleCode.Manager, IsActive = true });
        Db.UserRefreshTokens.Add(new UserRefreshToken { UserId = UserId, SessionId = "campaign-test", TokenHash = "campaign-test-hash",
            ExpiresAt = DateTime.UtcNow.AddDays(1) });
        if (!await Db.RolePermissions.AnyAsync(row => row.RoleId == 3 && row.PermissionId == (int)PermissionCode.EditRestaurantInfo))
            Db.RolePermissions.Add(new RolePermission { RoleId = 3, PermissionId = (int)PermissionCode.EditRestaurantInfo });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    /// <summary>Storage-a yazmadan yalnız əvvəlcədən yoxlanmış upload sətirinin sintetik metadata-sını yaradır.</summary>
    internal async Task<int> ImageAsync(string extension = ".jpg", string? createdBy = null, int typeId = 8)
    {
        var file = new Domain.Entities.File { Token = Guid.NewGuid().ToString("N"), Name = "campaign-test", Extension = extension,
            Size = 100, Url = "", FileTypeId = typeId, CreatedBy = createdBy ?? UserId.ToString() };
        Db.Files.Add(file);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return file.Id;
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();

}
