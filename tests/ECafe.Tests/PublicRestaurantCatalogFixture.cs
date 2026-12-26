using AutoMapper;
using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Mappings;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.RestaurantGroup;
using ECafe.Application.Repository;
using ECafe.Application.Services;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.Restaurant.Concrete;
using ECafe.Application.Services.Restaurant.Schedule;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ECafe.Tests;

internal sealed partial class PublicRestaurantCatalogFixture : IAsyncDisposable
{
    internal static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-14T22:30:00Z");
    internal static readonly DateOnly Today = new(2026, 12, 15);
    internal ECafeDbContext Db { get; }
    internal RestaurantManager Service { get; }

    /// <summary>Həqiqi repository, mapper və depozit xidmətini yalnız test DB-də sabit saatla birləşdirir.</summary>
    internal PublicRestaurantCatalogFixture(ECafeDbContext? db = null, DateTimeOffset? now = null, DefaultHttpContext? http = null)
    {
        Db = db ?? new(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var accessor = new HttpContextAccessor { HttpContext = http ?? new DefaultHttpContext() };
        var mapper = new MapperConfiguration(options => options.AddProfile<RestaurantProfile>(), NullLoggerFactory.Instance).CreateMapper();
        var configuration = new ConfigurationBuilder().Build();
        var restaurants = new RestaurantRepository(Db);
        var audit = Mock.Of<IAuditLogService>();
        Service = new(accessor, mapper, configuration, restaurants,
            new RestaurantDepositService(accessor, mapper, configuration, new BaseRepository<RestaurantDepositRule>(Db), restaurants, audit),
            Mock.Of<IRestaurantGroupRepository>(), Mock.Of<IEmailOutboxService>(), Mock.Of<IMinioService>(),
            new UserRestaurantRepository(Db), Mock.Of<IFileRepository>(), audit, Mock.Of<IUserRestaurantAccessCache>(),
            NullLogger<RestaurantManager>.Instance, new UserRepository(Db), Mock.Of<IPasswordSetupService>(),
            Mock.Of<IApplicationDbTransactionFactory>(), Mock.Of<IRestaurantScheduleService>(),
            new ECafe.Infrastructure.Services.Campaigns.CampaignDiscovery(Db),
            new ECafe.Application.Services.RestaurantReviews.RestaurantReviewSummary(new BaseRepository<Review>(Db)), new PublicRestaurantCatalogClock(now ?? Now));
    }

    /// <summary>Yalnız sintetik kataloq qurur; aktivlik, müqavilə, qrup, gecə növbəsi və tarix depozitlərini ayırır.</summary>
    internal async Task SeedAsync()
    {
        var brand = new RestaurantGroup { Id = 3001, Name = "Test brand" };
        for (var index = 1; index <= 7; index++)
        {
            var restaurant = new Restaurant
            {
                Id = 2000 + index, Name = $"Catalog {index}", Location = "Synthetic", Phone = $"test-{index}",
                IsActive = index != 6, TimeZone = index == 2 ? "America/Los_Angeles" : "Asia/Baku",
                RestaurantGroup = index is 1 or 3 or 6 ? brand : null,
                WorkingHours = index == 4 ? [] :
                [new() { DayOfWeek = DayOfWeek.Monday, OpensAt = new(21, 0), ClosesAt = new(3, 0), CloseDayOffset = 1 }],
                Contracts = [new() { ContractNumber = $"CAT-{index}", StatusId = StatusIds.Contract(index == 7 ? ContractStatus.Expired : ContractStatus.Active) }]
            };
            if (index == 2)
                restaurant.WorkingHours = [new() { DayOfWeek = DayOfWeek.Monday, OpensAt = new(9, 0), ClosesAt = new(17, 0) }];
            Db.Restaurants.Add(restaurant);
        }
        Db.RestaurantDepositRules.AddRange(
            new() { RestaurantId = 2001, ReservationDate = Today, Amount = 20 },
            new() { RestaurantId = 2002, ReservationDate = Today.AddDays(-1), Amount = 10 },
            new() { RestaurantId = 2002, ReservationDate = Today, Amount = 99 },
            new() { RestaurantId = 2003, ReservationDate = Today, Amount = 30 },
            new() { RestaurantId = 2005, ReservationDate = Today, Amount = 12.01m });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    /// <summary>Kataloq sorğusunu eyni production xidmətinə ötürür; səhifə və gün sərhədləri testdən seçilir.</summary>
    internal Task<PaginatedList<PublicRestaurantListItemDto>> ListAsync(PublicRestaurantCatalogFilter? filter = null,
        string? search = null, DateOnly? date = null, int page = 1, int size = 20)
        => Service.GetPublicRestaurantsAsync(new PaginationFilter(page, size), search, date, filter);

    public ValueTask DisposeAsync() => Db.DisposeAsync();

}
