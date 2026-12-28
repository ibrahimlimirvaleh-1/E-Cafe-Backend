using System.Net;
using System.Net.Http.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantReviews;
using ECafe.Application.DTOs.VisitReviews;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Application.Services.RestaurantCampaigns;
using ECafe.Application.Services.RestaurantReviews;
using ECafe.Application.Services.VisitReviews;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.TableSession;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRefreshToken;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using static ECafe.Tests.RestaurantReviewFixture;
using static ECafe.Tests.RestaurantReviewHttpTests;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    private const string FeedbackRoot = "/api/v1/restaurants/8301/visit-reviews";
    private const string FeedbackVisit = "/api/v1/restaurants/8301/visits/8401/visit-reviews";
    private const string ServiceFeed = "/api/v1/public/restaurants/8301/visit-reviews/service";
    private const string FoodFeed = "/api/v1/public/restaurants/8301/items/8301/visit-reviews";

    [StockPostgresFact]
    public async Task VisitFeedbackHttpSeparatesRatingsAndKeepsModerationAcrossDeletedAndArchivedFood()
    {
        await using var database = await Database.CreateAsync(1);
        await using var seed = new RestaurantReviewFixture(database.Context());
        await seed.SeedAsync();
        await seed.Service.CreateAsync(RestaurantId, new(Guid.NewGuid(), VisitId, 0, 4.2m, null), default);
        var refunded = DateTime.UtcNow;
        seed.Db.Payments.Add(new Payment
        {
            RestaurantId = RestaurantId, TableSessionId = VisitId, BillFingerprint = "local-test-refund",
            Amount = 10, PaymentMethodId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentMethod, (int)PaymentMethod.Online),
            PaymentStatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.PaymentStatus, (int)PaymentStatus.Refunded),
            PaidAt = refunded.AddMinutes(-10), RefundedAt = refunded
        });
        await seed.Db.SaveChangesAsync();
        await using var app = await HostAsync(seed, configure: services => services.AddScoped(sp =>
            VisitFeedbackService(sp.GetRequiredService<ECafeDbContext>(), sp.GetRequiredService<IHttpContextAccessor>())));
        using var client = app.GetTestClient();

        Authenticate(client, Other, 5);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(FeedbackVisit)).StatusCode);
        Authenticate(client, Customer, 5);
        var context = (await client.GetFromJsonAsync<VisitFeedbackCustomerContext>(FeedbackVisit))!;
        Assert.True(context.Service.CanCreate);
        var eligibleFood = Assert.Single(context.Foods.Items);
        Assert.Equal(RestaurantId, eligibleFood.ItemId);
        Assert.True(eligibleFood.CanCreate);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(FeedbackVisit,
            new { requestId = Guid.NewGuid(), expectedVersion = 0, rating = 4 })).StatusCode);

        var service = await CreateFeedbackAsync(client, new(Guid.NewGuid(), 0, null, 3, "Service only"));
        var request = new VisitFeedbackCreateRequest(Guid.NewGuid(), 0, RestaurantId, 5, "Food only");
        var food = await CreateFeedbackAsync(client, request);
        Assert.NotEqual(service.TargetId, food.TargetId);
        Assert.Equal(food, await CreateFeedbackAsync(client, request with { Rating = 5.00m }));
        Assert.Equal(food, await client.GetFromJsonAsync<VisitFeedbackReceipt>(FeedbackRoot + "/operations/" + request.RequestId));
        Assert.Equal(4.2m, (await client.GetFromJsonAsync<PublicReviewPage>("/api/v1/public/restaurants/8301/reviews"))!.Summary.Average);
        Assert.Equal(3m, (await client.GetFromJsonAsync<PublicReviewPage>(ServiceFeed))!.Summary.Average);

        Authenticate(client, Other, 5);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(FeedbackRoot + "/" + food.ReviewId + "/like",
            new ReviewLikeRequest(Guid.NewGuid(), 0, true))).StatusCode);
        Authenticate(client, Manager, 3);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FeedbackRoot + "/management/" + food.ReviewId + "/reply",
            new VisitFeedbackReplyRequest(Guid.NewGuid(), "Restaurant reply"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FeedbackRoot + "/management/" + food.ReviewId + "/report",
            new ReviewReportRequest(Guid.NewGuid(), "Report does not hide"))).StatusCode);
        var managerPage = (await client.GetFromJsonAsync<ReviewPage<VisitFeedbackManagementRow>>(FeedbackRoot + "/management?kind=food"))!;
        Assert.False(Assert.Single(managerPage.Items).CanReply);
        var visibility = "/api/v1/platform/visit-reviews/8301/" + food.TargetId + "/visibility";
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(visibility,
            new ReviewModerationRequest(Guid.NewGuid(), 1, true, "No moderator access"))).StatusCode);

        Authenticate(client, Customer, 5);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(FeedbackRoot + "/mine/" + food.ReviewId,
            new ReviewEditRequest(Guid.NewGuid(), 1, 4, "Edited food"))).StatusCode);
        var publicRow = Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>(FoodFeed))!.Items);
        Assert.Equal(1, publicRow.LikeCount);
        Assert.Equal("Restaurant reply", publicRow.Reply!.Body);
        var publicText = await client.GetStringAsync(FoodFeed);
        Assert.DoesNotContain("visitId", publicText);
        Assert.DoesNotContain("PRIVATE_SURNAME", publicText);
        Assert.DoesNotContain("Report does not hide", publicText);

        Authenticate(client, Admin, 1);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(visibility,
            new ReviewModerationRequest(Guid.NewGuid(), 2, true, "Privacy"))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<PublicReviewPage>(FoodFeed))!.Items);

        Authenticate(client, Customer, 5);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FeedbackRoot + "/mine/" + food.ReviewId + "/delete",
            new ReviewVersionRequest(Guid.NewGuid(), 3))).StatusCode);
        var recreated = await CreateFeedbackAsync(client, new(Guid.NewGuid(), 4, RestaurantId, 2, "Second ID"));
        Assert.NotEqual(food.ReviewId, recreated.ReviewId);
        Assert.Equal(food.TargetId, recreated.TargetId);
        Assert.Equal(food, await CreateFeedbackAsync(client, request));
        Assert.Empty((await client.GetFromJsonAsync<PublicReviewPage>(FoodFeed))!.Items);
        Assert.Empty((await client.GetFromJsonAsync<ReviewReactionView[]>(FeedbackRoot + "/reactions?reviewIds=" + recreated.ReviewId))!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(FeedbackRoot + "/" + recreated.ReviewId + "/like",
            new ReviewLikeRequest(Guid.NewGuid(), 0, true))).StatusCode);
        Assert.Equal("AwaitingAdminReview", Assert.Single((await client.GetFromJsonAsync<VisitFeedbackCustomerContext>(FeedbackVisit))!.Foods.Items).Review!.Visibility);

        seed.Db.ChangeTracker.Clear();
        var item = await seed.Db.Items.SingleAsync(row => row.Id == RestaurantId);
        item.IsActive = false; await seed.Db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(FoodFeed)).StatusCode);
        Assert.NotNull(Assert.Single((await client.GetFromJsonAsync<VisitFeedbackCustomerContext>(FeedbackVisit))!.Foods.Items).Review);
        item.IsActive = true; await seed.Db.SaveChangesAsync();
        Assert.Empty((await client.GetFromJsonAsync<PublicReviewPage>(FoodFeed))!.Items);

        Authenticate(client, Admin, 1);
        var review = Assert.Single((await client.GetFromJsonAsync<ReviewPage<VisitFeedbackAdminRow>>("/api/v1/platform/visit-reviews?kind=food"))!.Items);
        Assert.Equal(1, review.ReportCount);
        Assert.Equal(recreated.ReviewId, review.Review.Id);
        Assert.Equal(food.ReviewId, Assert.Single((await client.GetFromJsonAsync<ReviewPage<ReviewReportView>>(
            "/api/v1/platform/visit-reviews/8301/" + food.TargetId + "/reports"))!.Items).ReviewId);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(visibility,
            new ReviewModerationRequest(Guid.NewGuid(), 5, false, "Reviewed"))).StatusCode);
        var historyUrl = "/api/v1/platform/visit-reviews/8301/" + food.TargetId + "/history";
        var history = (await client.GetFromJsonAsync<ReviewHistoryPage>(historyUrl))!;
        Assert.Equal(new[] { "Reviewed", "Privacy" }, history.Items.Select(row => row.Reason).ToArray());
        Authenticate(client, Manager, 3);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(historyUrl)).StatusCode);
        publicRow = Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>(FoodFeed))!.Items);
        Assert.Null(publicRow.Reply);
        Assert.Equal(0, publicRow.LikeCount);
        Assert.Equal(2m, publicRow.Rating);
        Assert.Equal(1, (await client.GetFromJsonAsync<PublicReviewPage>(ServiceFeed))!.Summary.Count);
    }

    [StockPostgresFact]
    public async Task VisitFeedbackHttpHidesUnavailableFoodOnlyFromPublicSurfacesAndRestoresItsHistory()
    {
        await using var database = await Database.CreateAsync(1);
        await using var seed = new RestaurantReviewFixture(database.Context());
        await seed.SeedAsync();
        await using var app = await HostAsync(seed, configure: services => services.AddScoped(sp =>
            VisitFeedbackService(sp.GetRequiredService<ECafeDbContext>(), sp.GetRequiredService<IHttpContextAccessor>())));
        using var client = app.GetTestClient();

        Authenticate(client, Customer, 5);
        await CreateFeedbackAsync(client, new(Guid.NewGuid(), 0, null, 3, null));
        var food = await CreateFeedbackAsync(client, new(Guid.NewGuid(), 0, RestaurantId, 5, "Saved food review"));
        var reactionsUrl = FeedbackRoot + "/reactions?reviewIds=" + food.ReviewId;
        var likeUrl = FeedbackRoot + "/" + food.ReviewId + "/like";
        Authenticate(client, Other, 5);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(likeUrl, new ReviewLikeRequest(Guid.NewGuid(), 0, true))).StatusCode);
        Assert.True(Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(reactionsUrl))!).Liked);

        var item = await seed.Db.Items.SingleAsync(row => row.Id == RestaurantId);
        Assert.True(item.IsActive);
        item.IsAvailable = false;
        await seed.Db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(FoodFeed)).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<ReviewReactionView[]>(reactionsUrl))!);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync(likeUrl, new ReviewLikeRequest(Guid.NewGuid(), 1, false))).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>(ServiceFeed))!.Items);

        Authenticate(client, Customer, 5);
        var ownReview = Assert.Single((await client.GetFromJsonAsync<VisitFeedbackCustomerContext>(FeedbackVisit))!.Foods.Items).Review;
        Assert.Equal(food.ReviewId, ownReview?.Id);
        Authenticate(client, Manager, 3);
        var managerPage = (await client.GetFromJsonAsync<ReviewPage<VisitFeedbackManagementRow>>(FeedbackRoot + "/management?kind=food"))!;
        Assert.Equal(food.ReviewId, Assert.Single(managerPage.Items).Review.Id);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(FeedbackRoot + "/management/" + food.ReviewId + "/reply",
            new VisitFeedbackReplyRequest(Guid.NewGuid(), "Reply while unavailable"))).StatusCode);

        item.IsAvailable = true;
        await seed.Db.SaveChangesAsync();
        Authenticate(client, Other, 5);
        var restored = Assert.Single((await client.GetFromJsonAsync<PublicReviewPage>(FoodFeed))!.Items);
        Assert.Equal(food.ReviewId, restored.Id);
        Assert.Equal(1, restored.LikeCount);
        Assert.Equal("Reply while unavailable", restored.Reply!.Body);
        Assert.True(Assert.Single((await client.GetFromJsonAsync<ReviewReactionView[]>(reactionsUrl))!).Liked);
    }

    [StockPostgresFact]
    public async Task VisitFeedbackMigrationAddsOwnTablesAndPreventsDroppingExistingReviewHistory()
    {
        await using var database = await Database.CreateAsync(1);
        await using var f = new RestaurantReviewFixture(database.Context());
        await f.SeedAsync();
        await f.Service.CreateAsync(RestaurantId, new(Guid.NewGuid(), VisitId, 0, 4m, "Existing restaurant review"), default);
        var migration = new AddVisitFeedbackReviews { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = f.Db.GetService<IMigrationsSqlGenerator>();
        foreach (var sql in generator.Generate(migration.DownOperations, f.Db.Model))
            await f.Db.Database.ExecuteSqlRawAsync(sql.CommandText);
        foreach (var sql in generator.Generate(migration.UpOperations, f.Db.Model))
            await f.Db.Database.ExecuteSqlRawAsync(sql.CommandText);
        Assert.False(f.Db.Database.HasPendingModelChanges());
        f.Actor();
        var manager = VisitFeedbackService(f.Db, Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == f.Http));
        await manager.CreateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 0, RestaurantId, 5m, null), default);
        var guard = generator.Generate(migration.DownOperations, f.Db.Model).First();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => f.Db.Database.ExecuteSqlRawAsync(guard.CommandText));
        Assert.Equal("P0001", error.SqlState);
        Assert.Single((await manager.PublicAsync(RestaurantId, RestaurantId, null, default)).Items);
        Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
    }

    [StockPostgresFact]
    public async Task VisitFeedbackRequiresClosedVisitAndServedNonCancelledProductWithOneConcurrentRow()
    {
        await using var database = await Database.CreateAsync(1);
        await using var seed = new RestaurantReviewFixture(database.Context());
        await seed.SeedAsync();
        await seed.VisitAsync(VisitId + 1);
        var open = await seed.Db.TableSessions.SingleAsync(row => row.Id == VisitId + 1);
        open.ClosedAt = null;
        open.StatusId = StatusIds.TableSession(TableSessionStatus.Open);
        var now = DateTime.UtcNow;
        for (var i = 1; i <= 3; i++)
            seed.Db.Items.Add(new Item { Id = RestaurantId + i, RestaurantId = RestaurantId, CategoryId = RestaurantId,
                Name = "extra " + i, BasePrice = 10, StatusId = StatusIds.Item(ItemStatus.Available), IsActive = true, IsAvailable = true });
        seed.Db.Orders.Add(new Order
        {
            TableSessionId = VisitId, RestaurantId = RestaurantId, TableId = RestaurantId, SourceId = 2, OpenedAt = now,
            ServedAt = now, StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Served),
            OrderItems =
            [
                new() { ItemId = RestaurantId, NameSnapshot = "repeat", Quantity = 2, CancelledQuantity = 1, UnitPrice = 10, UnitPriceSnapshot = 10, LineTotal = 10 },
                new() { ItemId = RestaurantId + 1, NameSnapshot = "cancelled", Quantity = 2, CancelledQuantity = 2, UnitPrice = 10, UnitPriceSnapshot = 10 },
                new() { ItemId = RestaurantId + 3, NameSnapshot = "other served food", Quantity = 1, UnitPrice = 10, UnitPriceSnapshot = 10, LineTotal = 10 }
            ]
        });
        seed.Db.Orders.Add(new Order
        {
            TableSessionId = VisitId, RestaurantId = RestaurantId, TableId = RestaurantId, SourceId = 2, OpenedAt = now,
            StatusId = StatusIds.Build(ECafe.Domain.Enums.StatusType.Order, (int)OrderStatus.Ready),
            OrderItems = [new() { ItemId = RestaurantId + 2, NameSnapshot = "only ready", Quantity = 1, UnitPrice = 10, UnitPriceSnapshot = 10, LineTotal = 10 }]
        });
        await seed.Db.SaveChangesAsync();
        seed.Actor();
        var initial = VisitFeedbackService(seed.Db, Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == seed.Http));
        var available = (await initial.CustomerAsync(RestaurantId, VisitId, null, default)).Foods.Items;
        Assert.Equal(new int?[] { RestaurantId + 3, RestaurantId }, available.Select(row => row.ItemId).ToArray());
        var openError = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            initial.CreateAsync(RestaurantId, VisitId + 1, new(Guid.NewGuid(), 0, null, 3, null), default));
        Assert.Equal(ErrorCode.ReviewVisitIneligible, openError.Code);
        foreach (var item in new[] { RestaurantId + 1, RestaurantId + 2 })
        {
            var unavailable = await Assert.ThrowsAsync<BusinessRuleException>(() =>
                initial.CreateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 0, item, 3, null), default));
            Assert.Equal(ErrorCode.ReviewVisitIneligible, unavailable.Code);
        }
        var request = new VisitFeedbackCreateRequest(Guid.NewGuid(), 0, RestaurantId, 3, null);
        var receipts = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var scope = new RestaurantReviewFixture(database.Context());
            return await VisitFeedbackService(scope.Db, Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == scope.Http))
                .CreateAsync(RestaurantId, VisitId, request, default);
        }));
        Assert.Single(receipts.Distinct());
        Assert.Single(await seed.Db.Set<VisitFeedback>().ToArrayAsync());
        Assert.Single(await seed.Db.Set<VisitFeedbackOperation>().ToArrayAsync());
        var separate = await initial.CreateAsync(RestaurantId, VisitId, new(Guid.NewGuid(), 0, RestaurantId + 3, 5, null), default);
        Assert.NotEqual(receipts[0].TargetId, separate.TargetId);
        Assert.Equal(3m, (await initial.PublicAsync(RestaurantId, RestaurantId, null, default)).Summary.Average);
        Assert.Equal(5m, (await initial.PublicAsync(RestaurantId, RestaurantId + 3, null, default)).Summary.Average);
    }

    /// <summary>Yalnız test transportunda həqiqi MVC cavabından əməliyyat receipt-ini oxuyur.</summary>
    private static async Task<VisitFeedbackReceipt> CreateFeedbackAsync(HttpClient client, VisitFeedbackCreateRequest request)
    {
        using var response = await client.PostAsJsonAsync(FeedbackVisit, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<VisitFeedbackReceipt>())!;
    }

    /// <summary>Yeni rəy qatını yalnız izolyasiya edilmiş sınaq konteksti, real repository və canlı rol yoxlamaları ilə qurur.</summary>
    private static VisitFeedbackManager VisitFeedbackService(ECafeDbContext db, IHttpContextAccessor http)
    {
        var restaurants = new RestaurantRepository(db);
        var users = new UserRepository(db);
        var sessions = new UserRefreshTokenRepository(db);
        var permissions = new BaseRepository<RolePermission>(db);
        var clock = TimeProvider.System;
        var access = new RestaurantReviewAccess(new ReservationSelectionAccess(users, sessions, permissions, restaurants, http, clock),
            new RestaurantCampaignAccess(restaurants, users, sessions, permissions, http, clock), users, sessions, permissions, http, clock);
        return new(new BaseRepository<VisitFeedbackTarget>(db), new BaseRepository<VisitFeedback>(db), new BaseRepository<VisitFeedbackReaction>(db),
            new BaseRepository<VisitFeedbackReport>(db), new BaseRepository<VisitFeedbackOperation>(db), new BaseRepository<AuditLog>(db),
            new TableSessionRepository(db), new BaseRepository<Item>(db), new BaseRepository<OrderItem>(db), sessions,
            new VisitFeedbackWriteLock(db), new RestaurantCampaignTestTransactions(db), access, clock);
    }
}
