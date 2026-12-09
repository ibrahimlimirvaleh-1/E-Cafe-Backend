using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Features.Commands.Reservation.Create;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Authorization;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MediatR;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationPreselectionTests
{
    [Fact]
    public async Task DefaultOffAndReadinessCannotBeActivatedByAClientFlag()
    {
        await using var f = new ReservationPreselectionFixture();
        var value = await f.Service.GetAsync(1, default);
        Assert.False(value.Enabled);
        Assert.Equal(1, value.Version);
        Assert.False(value.Ready);
        Assert.False(value.CanEnable);
        Assert.False(value.CanCreateSelection);
        Assert.False(value.ExistingSelectionSupported);
        Assert.Equal(nameof(ErrorCode.PreselectionFlowNotReady), value.UnavailableReasonCode);
        Assert.Equal("arrivalConsentAndOrderConversion", Assert.Single(value.Blockers));
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SetAsync(1, new(true, 1), default));
        Assert.Equal(ErrorCode.PreselectionFlowNotReady, error.Code);
        Assert.False((await f.Db.Restaurants.SingleAsync()).ReservationPreselectionEnabled);
        Assert.Empty(f.Audit.Invocations);
    }

    [Fact]
    public async Task DisablingOnlyChangesTheSettingAndReplaysWithoutAnotherAudit()
    {
        await using var f = new ReservationPreselectionFixture();
        var restaurant = await f.Db.Restaurants.SingleAsync();
        restaurant.ReservationPreselectionEnabled = true;
        await f.Db.SaveChangesAsync();
        var actual = await f.Service.SetAsync(1, new(false, 1), default);
        Assert.False(actual.Enabled);
        Assert.Equal(2, actual.Version);
        Assert.False(actual.CanCreateSelection);
        Assert.Equal(actual, await f.Service.SetAsync(1, new(false, 2), default));
        Assert.Single(f.Audit.Invocations, call => Equals(call.Arguments[1], AuditActions.ReservationPreselectionSettingChanged));
        Assert.Empty(await f.Db.Reservations.ToListAsync());
        Assert.Empty(await f.Db.Orders.ToListAsync());
        Assert.Empty(await f.Db.Payments.ToListAsync());
        Assert.Empty(await f.Db.InventoryMovements.ToListAsync());
        var stale = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SetAsync(1, new(false, 1), default));
        Assert.Equal(ErrorCode.PreselectionSettingChanged, stale.Code);
    }

    [Theory]
    [InlineData("header")]
    [InlineData("role")]
    [InlineData("assignment")]
    [InlineData("permission")]
    [InlineData("account")]
    [InlineData("version")]
    [InlineData("session")]
    public async Task ManagerAccessUsesCurrentProfileAccountSessionAndPermission(string change)
    {
        await using var f = new ReservationPreselectionFixture();
        switch (change)
        {
            case "header": f.Http.Request.Headers[RequestHeaderNames.ActiveRestaurantId] = "2"; break;
            case "role": f.Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = "1"; break;
            case "assignment": (await f.Db.UserRestaurants.SingleAsync()).IsActive = false; break;
            case "permission": f.Db.RolePermissions.Remove(await f.Db.RolePermissions.SingleAsync()); break;
            case "account": (await f.Db.Users.SingleAsync()).IsActive = false; break;
            case "version": (await f.Db.Users.SingleAsync()).SessionVersion++; break;
            case "session": (await f.Db.UserRefreshTokens.SingleAsync()).RevokedAt = DateTime.UtcNow; break;
        }
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(1, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.SetAsync(1, new(false, 1), default));
    }

    [Theory]
    [InlineData(RoleCode.SuperAdmin)]
    [InlineData(RoleCode.Owner)]
    [InlineData(RoleCode.Waiter)]
    [InlineData(RoleCode.Kitchen)]
    [InlineData(RoleCode.Customer)]
    public async Task NoOtherActualRestaurantRoleCanUseManagerSetting(RoleCode role)
    {
        await using var f = new ReservationPreselectionFixture();
        (await f.Db.UserRestaurants.SingleAsync()).RoleId = (int)role;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(1, default));
    }

    [Theory]
    [InlineData("assignment")]
    [InlineData("permission")]
    [InlineData("contract")]
    public async Task WaitingMutationRechecksAuthorizationAfterSharedRestaurantLock(string change)
    {
        await using var f = new ReservationPreselectionFixture();
        f.AtLock = async () =>
        {
            if (change == "assignment") (await f.Db.UserRestaurants.SingleAsync()).IsActive = false;
            else if (change == "permission") f.Db.RolePermissions.Remove(await f.Db.RolePermissions.SingleAsync());
            else (await f.Db.RestaurantContracts.SingleAsync()).EndDate = DateTime.UtcNow.AddDays(-1);
            await f.Db.SaveChangesAsync();
        };
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.SetAsync(1, new(false, 1), default));
        Assert.Empty(f.Audit.Invocations);
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("deleted")]
    [InlineData("expired")]
    [InlineData("contract")]
    public async Task PublicAvailabilityCannotExposeInactiveOrUncontractedRestaurant(string change)
    {
        await using var f = new ReservationPreselectionFixture();
        if (change == "inactive") (await f.Db.Restaurants.SingleAsync()).IsActive = false;
        if (change == "deleted") (await f.Db.Restaurants.SingleAsync()).IsDeleted = true;
        if (change == "expired") (await f.Db.RestaurantContracts.SingleAsync()).EndDate = DateTime.UtcNow.AddDays(-1);
        if (change == "contract") (await f.Db.RestaurantContracts.SingleAsync()).StatusId = 0;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetPublicAsync(1, default));
    }

    [Fact]
    public async Task EvenPersistedTrueCannotAdvertiseSelectionUntilTheWholeFlowExists()
    {
        await using var f = new ReservationPreselectionFixture();
        (await f.Db.Restaurants.SingleAsync()).ReservationPreselectionEnabled = true;
        await f.Db.SaveChangesAsync();
        var value = await f.Service.GetPublicAsync(1, default);
        Assert.False(value.Enabled);
        Assert.False(value.CanCreateSelection);
        Assert.False(value.ExistingSelectionSupported);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetPublicAsync(2, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(2, default));
    }

    [Fact]
    public async Task SelectedActualManagerCanHaveADifferentGlobalAccountRole()
    {
        await using var f = new ReservationPreselectionFixture();
        (await f.Db.Users.SingleAsync()).RoleId = (int)RoleCode.Owner;
        await f.Db.SaveChangesAsync();
        var identity = (ClaimsIdentity)f.Http.User.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.Role)!);
        identity.AddClaim(new(ClaimTypes.Role, ((int)RoleCode.Owner).ToString()));
        Assert.Equal(1, (await f.Service.GetAsync(1, default)).RestaurantId);
        f.Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = ((int)RoleCode.Owner).ToString();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(1, default));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task InvalidVersionCannotStartASettingChange(long version)
    {
        await using var f = new ReservationPreselectionFixture();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SetAsync(1, new(false, version), default));
        Assert.Equal(ErrorCode.PreselectionRequestInvalid, error.Code);
        Assert.Empty(f.Audit.Invocations);
    }

    [Fact]
    public async Task CancelledReadStopsBeforeQueriesAndCannotAdvertiseAvailability()
    {
        await using var f = new ReservationPreselectionFixture();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.GetAsync(1, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service.GetPublicAsync(1, cancellation.Token));
    }

    [Theory]
    [InlineData("items")]
    [InlineData("cart")]
    [InlineData("preorder")]
    [InlineData("ready")]
    [InlineData("enabled")]
    [InlineData("restaurantId")]
    public void UnknownCreateFieldsCannotBeSilentlyDiscarded(string property)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateReservationRequest>(
            "{\"tableId\":1,\"peopleCount\":2,\"" + property + "\":[]}", new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"enabled\":true}")]
    [InlineData("{\"expectedVersion\":1}")]
    [InlineData("{\"enabled\":true,\"expectedVersion\":1,\"ready\":true}")]
    public void SettingBodyCannotSupplyReadinessOrOmitRequiredFields(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SetPreselectionSettingRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReservationControllerPreservesCanonicalProductsAndOptionalDepositQuote(bool withQuote)
    {
        IReadOnlyList<ReservationPreselectionItemRequest> items = [new(10, 1, "Az sekerli")];
        var requestId = Guid.NewGuid();
        decimal? expectedDepositAmount = withQuote ? 12.50m : null;
        var mediator = new Mock<IMediator>();
        mediator.Setup(value => value.Send<ReservationResponse>(It.IsAny<CreateReservationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReservationResponse { Id = 10 });
        using var services = new ServiceCollection().AddSingleton(mediator.Object).BuildServiceProvider();
        var controller = new ReservationController { ControllerContext = new ControllerContext
            { HttpContext = new DefaultHttpContext { RequestServices = services } } };
        await controller.Create(1, new CreateReservationRequest { PreselectionItems = items, PreselectionRequestId = requestId,
            ExpectedDepositAmount = expectedDepositAmount }, default);
        mediator.Verify(value => value.Send<ReservationResponse>(It.Is<CreateReservationCommand>(command =>
            command.RestaurantId == 1 && ReferenceEquals(command.PreselectionItems, items) &&
            command.PreselectionRequestId == requestId && command.PreselectionItems![0].Note == "Az sekerli" &&
            command.ExpectedDepositAmount == expectedDepositAmount), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void EndpointMetadataAndSchemaPreserveAuthorizationAndConcurrency()
    {
        var type = typeof(ReservationPreselectionController);
        Assert.Contains(type.GetCustomAttributes<AuthorizeAttribute>(), attribute => attribute.Roles == null && attribute.Policy == null);
        Assert.Equal("Permission:" + (int)PermissionCode.EditRestaurantInfo, type.GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        Assert.NotNull(type.GetCustomAttribute<RequireActiveRestaurantContractAttribute>());
        Assert.True(type.GetCustomAttribute<ResponseCacheAttribute>()!.NoStore);
        Assert.NotNull(typeof(PublicReservationPreselectionController).GetCustomAttribute<AllowAnonymousAttribute>());
        using var f = new ECafe.Infrastructure.Context.ECafeDbContext(new DbContextOptionsBuilder<ECafe.Infrastructure.Context.ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var entity = f.Model.FindEntityType(typeof(ECafe.Domain.Entities.Restaurant))!;
        Assert.Equal(false, entity.FindProperty(nameof(ECafe.Domain.Entities.Restaurant.ReservationPreselectionEnabled))!.GetDefaultValue());
        Assert.True(entity.FindProperty(nameof(ECafe.Domain.Entities.Restaurant.ReservationPreselectionVersion))!.IsConcurrencyToken);
    }

    [Fact]
    public void AllNewErrorsHaveAzEnRuMessages()
    {
        var bundle = new TranslationBootstrap().Snapshot.Entries;
        foreach (var code in new[] { ErrorCode.PreselectionFlowNotReady, ErrorCode.PreselectionDisabled,
            ErrorCode.PreselectionSettingChanged, ErrorCode.PreselectionRequestInvalid })
        {
            var text = bundle["api.error." + code];
            Assert.All(new[] { text.Az, text.En, text.Ru }, message => Assert.False(string.IsNullOrWhiteSpace(message)));
        }
        var ui = bundle.Where(pair => pair.Key.StartsWith("ui.preselection.", StringComparison.Ordinal)).ToList();
        Assert.Equal(51, ui.Count);
        Assert.All(ui, pair =>
        {
            Assert.All(new[] { pair.Value.Az, pair.Value.En, pair.Value.Ru }, message => Assert.False(string.IsNullOrWhiteSpace(message)));
            Assert.True(TranslationPolicy.Placeholders(pair.Value.Az).SetEquals(TranslationPolicy.Placeholders(pair.Value.En)));
            Assert.True(TranslationPolicy.Placeholders(pair.Value.Az).SetEquals(TranslationPolicy.Placeholders(pair.Value.Ru)));
        });
    }
}
