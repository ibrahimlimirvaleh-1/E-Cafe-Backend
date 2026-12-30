using System.Reflection;
using System.Security.Claims;
using AutoMapper;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.Table;
using ECafe.Application.Repositories.TableSession;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.TableSessions.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class WalkInTableSessionTests
{
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(101)]
    public async Task InvalidGuestCountNeverStartsATransaction(int guests)
    {
        var transactions = new Mock<IApplicationDbTransactionFactory>(MockBehavior.Strict);
        var service = Create(transactions.Object);
        var error = await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.BadRequestException>(() => service.OpenAsync(1,
            new(Guid.NewGuid(), 1, guests, DateTimeOffset.UtcNow.AddHours(1), true)));
        Assert.Equal(ErrorCode.WalkInRequestInvalid, error.Code);
        Assert.Empty(transactions.Invocations);
    }

    [Fact]
    public void RequestCannotSupplyWaiterCustomerStatusOpeningTimeOrRestaurant()
    {
        var fields = typeof(OpenWalkInTableSessionRequest).GetProperties().Select(property => property.Name).Order().ToArray();
        Assert.Equal(new[] { "CustomerConsent", "ExpectedMustVacateAt", "PeopleCount", "RequestId", "TableId" }, fields);
    }

    [Theory]
    [InlineData(nameof(TableSessionFlowController.OpenWalkIn))]
    [InlineData(nameof(TableSessionFlowController.CompleteWalkIn))]
    public void MutatingRoutesKeepManageOrdersPermission(string name)
    {
        var method = typeof(TableSessionFlowController).GetMethod(name)!;
        Assert.Equal($"Permission:{(int)PermissionCode.ManageOrders}", method.GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        if (name == nameof(TableSessionFlowController.CompleteWalkIn))
            Assert.DoesNotContain(method.GetParameters(), parameter => parameter.GetCustomAttribute<Microsoft.AspNetCore.Mvc.FromBodyAttribute>() != null);
    }

    [Fact]
    public void RestaurantCompletionUsesManagementPermissionWithoutGrantingOrderManagement()
    {
        var method = typeof(TableSessionFlowController).GetMethod(nameof(TableSessionFlowController.CompleteWalkInForRestaurant))!;
        Assert.Equal($"Permission:{(int)PermissionCode.ManageReservations}", method.GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        Assert.Equal(ECafe.Application.Routes.Routes.TableSessionFlow.CompleteWalkInForRestaurant,
            method.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpPostAttribute>()!.Template);
        Assert.DoesNotContain(method.GetParameters(), parameter => parameter.GetCustomAttribute<Microsoft.AspNetCore.Mvc.FromBodyAttribute>() != null);
    }

    [Fact]
    public void WalkInDepartureTimeTriggersReviewButNeverAutomaticallyClosesTheSession()
    {
        var due = DateTime.UtcNow;
        var session = new TableSession { StatusId = 7001, OpenedAt = due.AddHours(-1), MustVacateAt = due };
        Assert.True(TableSessionCloseReviewPolicy.RequiresReview(session, due));
        Assert.Null(session.ClosedAt);
        session.CloseReviewDueAt = due.AddHours(1);
        Assert.False(TableSessionCloseReviewPolicy.RequiresReview(session, due));
        Assert.Equal(due, session.MustVacateAt);
    }

    [Theory]
    [InlineData("az")] [InlineData("en")] [InlineData("ru")]
    public void AdmissionErrorsAreLocalized(string language)
    {
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        foreach (var name in new[] { "WalkInRequestInvalid", "WalkInRequestConflict", "WalkInTermsChanged", "WalkInConsentRequired" })
            Assert.False(string.IsNullOrWhiteSpace(messages["api.error." + name]));
        foreach (var key in new[] { "open", "consent", "pending", "unknown", "alreadyClosed", "retryClose" })
            Assert.False(string.IsNullOrWhiteSpace(messages["ui.walkIn." + key]));
    }

    [Fact]
    public void ChangedHoursCanShortenButNeverExtendTheAgreedWalkInDepartureTime()
    {
        var opened = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
        var agreed = opened.AddHours(8);
        var hour = new RestaurantWorkingHour { DayOfWeek = DayOfWeek.Saturday, OpensAt = new(9, 0), ClosesAt = new(22, 0) };
        var session = new TableSession { OpenedAt = opened, MustVacateAt = agreed, StatusId = 7001,
            Restaurant = new Restaurant { TimeZone = "UTC", WorkingHours = [hour] } };
        Assert.Equal(agreed, TableSessionCloseReviewPolicy.GetWalkInMustVacateAt(session));
        hour.ClosesAt = new(15, 0);
        Assert.Equal(opened.AddHours(5), TableSessionCloseReviewPolicy.GetWalkInMustVacateAt(session));
        Assert.Equal(opened.AddHours(5), TableSessionCloseReviewPolicy.GetDueAt(session));
        Assert.Equal(agreed, session.MustVacateAt);
        hour.ClosesAt = new(23, 0);
        Assert.Equal(agreed, TableSessionCloseReviewPolicy.GetWalkInMustVacateAt(session));
    }

    [Fact]
    public void AuditLabelsUseTheExistingLiteralTranslationMatcher()
    {
        var matcher = new TranslationBootstrap().SourceMatcher;
        Assert.Equal("api.literal.WalkInTableOpened", matcher.Match("Rezervasiyasız masa açıldı")!.Key);
        Assert.Equal("api.literal.WalkInTableCompleted", matcher.Match("Rezervasiyasız masa xidməti bitdi")!.Key);
    }

    /// <summary>Giriş yoxlaması sınağında aktiv ofisiant verir; repository və transaction çağırışı gözlənmədən girişin rəddini ölçür.</summary>
    private static WalkInTableSessionManager Create(IApplicationDbTransactionFactory transactions)
    {
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("userId", "1"), new Claim("restaurantId", "1"), new Claim(ClaimTypes.Role, "4")], "test")) };
        var assignments = new Mock<IUserRestaurantRepository>();
        assignments.Setup(repository => repository.GetActiveRoleIdAsync(1, 1)).ReturnsAsync(4);
        return new(Mock.Of<IHttpContextAccessor>(accessor => accessor.HttpContext == context), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(),
            Mock.Of<IRestaurantRepository>(), Mock.Of<ITableRepository>(), Mock.Of<ITableSessionRepository>(), assignments.Object,
            transactions, Mock.Of<IAuditLogService>(), TimeProvider.System,
            new ECafe.Application.Services.Packages.RestaurantPackageAccess(
                Mock.Of<ECafe.Application.Repositories.RestaurantContract.IRestaurantContractRepository>(),
                Mock.Of<IRestaurantRepository>(), TimeProvider.System));
    }
}
