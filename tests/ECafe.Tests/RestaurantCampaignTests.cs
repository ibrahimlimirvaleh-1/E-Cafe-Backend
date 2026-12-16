using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class RestaurantCampaignTests
{
    [Fact]
    public async Task TextOnlyDraftPublishEditAndManualUnpublishPreserveRecord()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var row = await f.Service.CreateAsync(RestaurantId, Request(), default);
        Assert.False(row.IsPublished);
        Assert.Null(row.ImageFileId);
        Assert.Null(row.ImageUrl);
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        var published = await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(1), true, default);
        Assert.True(published.IsPublished);
        Assert.Equal(2, published.Version);
        Assert.NotNull(published.PublishedAt);
        Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        var edited = await f.Service.UpdateAsync(RestaurantId, row.Id, new(2, "Changed", "Text-only campaign", null), default);
        Assert.True(edited.IsPublished);
        Assert.Equal("Changed", Assert.Single((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items).Title);
        var hidden = await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(3), false, default);
        Assert.False(hidden.IsPublished);
        Assert.Null(hidden.PublishedAt);
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId, null, default)).Items);
        Assert.Single((await f.Service.PageAsync(RestaurantId, null, default)).Items);
        Assert.Equal(4, await f.Db.OutboxEvents.CountAsync());
    }

    [Fact]
    public async Task SameCreateIntentRecoversAfterResponseLossAndLaterEdit()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var request = Request();
        var first = await f.Service.CreateAsync(RestaurantId, request, default);
        var replay = await f.Service.CreateAsync(RestaurantId, request with { Title = "  Campaign  " }, default);
        Assert.Equal(first.Id, replay.Id);
        await f.Service.UpdateAsync(RestaurantId, first.Id, new(1, "Edited", "Body", null), default);
        Assert.Equal("Edited", (await f.Service.CreateAsync(RestaurantId, request, default)).Title);
        Assert.Equal(first.Id, (await f.Service.ByRequestAsync(RestaurantId, request.RequestId, default)).Id);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateAsync(RestaurantId, request with { Body = "Other" }, default));
        Assert.Equal(ErrorCode.CampaignRequestConflict, error.Code);
        Assert.Single(await f.Db.RestaurantCampaigns.ToListAsync());
        Assert.Equal(2, await f.Db.OutboxEvents.CountAsync());
    }

    [Fact]
    public async Task StaleWriteNeverOverwritesAndNoopPublishDoesNotIncrementVersion()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var row = await f.Service.CreateAsync(RestaurantId, Request(), default);
        var published = await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(1), true, default);
        Assert.Equal(2, (await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(2), true, default)).Version);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.UpdateAsync(RestaurantId, row.Id, new(1, "Stale", "Body", null), default));
        Assert.Equal(ErrorCode.CampaignChanged, error.Code);
        Assert.Equal("Campaign", (await f.Service.GetAsync(RestaurantId, row.Id, default)).Title);
        Assert.Equal(2, await f.Db.OutboxEvents.CountAsync());
    }

    [Theory]
    [InlineData("", "Body")]
    [InlineData("Title", " ")]
    [InlineData("Bad\nTitle", "Body")]
    [InlineData("Title", "Bad\u0000body")]
    public async Task InvalidTextIs400WithoutPersistence(string title, string body)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var error = await Assert.ThrowsAsync<BadRequestException>(() => f.Service.CreateAsync(RestaurantId, Request() with { Title = title, Body = body }, default));
        Assert.Equal(400, error.StatusCode);
        Assert.Empty(await f.Db.RestaurantCampaigns.ToListAsync());
    }

    [Theory]
    [InlineData(121, 1)]
    [InlineData(1, 601)]
    public void ExistingTechnicalTextLimitsAreEnforced(int title, int body)
        => Assert.Throws<BadRequestException>(() => RestaurantCampaignPolicy.Normalize(new('t', title), new('b', body)));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task OtherActualRolesCannotManageEvenWithForgedSelectedManagerHeader(int role)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var user = await f.Db.Users.SingleAsync(row => row.Id == UserId);
        user.RoleId = role;
        var assignment = await f.Db.UserRestaurants.SingleAsync();
        assignment.RoleId = role;
        await f.Db.SaveChangesAsync();
        f.SetPrincipal(globalRole: role);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.PageAsync(RestaurantId, null, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.CreateAsync(RestaurantId, Request(), default));
    }

    [Fact]
    public async Task GlobalOwnerWithRealSelectedManagerAssignmentRemainsSupportedWithoutOwnerWriteGrant()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var user = await f.Db.Users.SingleAsync(row => row.Id == UserId);
        user.RoleId = 2;
        await f.Db.SaveChangesAsync();
        f.SetPrincipal(globalRole: 2);
        Assert.False((await f.Service.CreateAsync(RestaurantId, Request(), default)).IsPublished);
        f.SetPrincipal(globalRole: 2, selectedRole: 2);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.PageAsync(RestaurantId, null, default));
    }

    [Fact]
    public async Task ForeignTenantAndObjectIdsNeverExposeCampaign()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var row = await f.Service.CreateAsync(RestaurantId, Request(), default);
        f.SetPrincipal(selectedRestaurant: RestaurantId + 1);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(RestaurantId + 1, row.Id, default));
        f.SetPrincipal();
        Assert.Empty((await f.Service.PublicPageAsync(RestaurantId + 1, null, default)).Items);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(RestaurantId, row.Id + 1, default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ByRequestAsync(RestaurantId, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task ManagerAssignedToBothRestaurantsCannotUseForeignCampaignOrRequestInSelectedBranch()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var request = Request();
        var row = await f.Service.CreateAsync(RestaurantId, request, default);
        f.Db.UserRestaurants.Add(new UserRestaurant { UserId = UserId, RestaurantId = RestaurantId + 1, RoleId = 3, IsActive = true });
        await f.Db.SaveChangesAsync();
        f.SetPrincipal(selectedRestaurant: RestaurantId + 1);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(RestaurantId + 1, row.Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ByRequestAsync(RestaurantId + 1, request.RequestId, default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.UpdateAsync(RestaurantId + 1, row.Id, new(1, "Wrong branch", "Body", null), default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ImageAsync(RestaurantId + 1, row.Id, false, default));
        Assert.Empty((await f.Service.PageAsync(RestaurantId + 1, null, default)).Items);
        Assert.Equal("Campaign", (await f.Db.RestaurantCampaigns.SingleAsync()).Title);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("version")]
    [InlineData("inactive-user")]
    [InlineData("inactive-assignment")]
    [InlineData("missing-permission")]
    [InlineData("missing-contract")]
    public async Task LiveSecurityChangesBlockReadsAndWrites(string change)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        if (change == "revoked") (await f.Db.UserRefreshTokens.SingleAsync()).RevokedAt = DateTime.UtcNow;
        if (change == "version") (await f.Db.Users.SingleAsync()).SessionVersion++;
        if (change == "inactive-user") (await f.Db.Users.SingleAsync()).IsActive = false;
        if (change == "inactive-assignment") (await f.Db.UserRestaurants.SingleAsync()).IsActive = false;
        if (change == "missing-permission") f.Db.RolePermissions.Remove(await f.Db.RolePermissions.SingleAsync());
        if (change == "missing-contract") (await f.Db.RestaurantContracts.FirstAsync(row => row.RestaurantId == RestaurantId)).StatusId = StatusIds.Contract(ContractStatus.Expired);
        await f.Db.SaveChangesAsync();
        Assert.IsAssignableFrom<BaseException>(await Record.ExceptionAsync(() => f.Service.PageAsync(RestaurantId, null, default)));
        Assert.IsAssignableFrom<BaseException>(await Record.ExceptionAsync(() => f.Service.CreateAsync(RestaurantId, Request(), default)));
        Assert.Empty(await f.Db.RestaurantCampaigns.ToListAsync());
    }

    [Fact]
    public async Task PublicListUsesOnlyCurrentRestaurantEligibilityAndNeverPrivateMetadata()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var row = await f.Service.CreateAsync(RestaurantId, Request(), default);
        await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(1), true, default);
        var json = System.Text.Json.JsonSerializer.Serialize(await f.Service.PublicPageAsync(RestaurantId, null, default));
        Assert.DoesNotContain("RequestId", json);
        Assert.DoesNotContain("CreatedBy", json);
        Assert.DoesNotContain("ImageFileId", json);
        var restaurant = await f.Db.Restaurants.SingleAsync(row => row.Id == RestaurantId);
        restaurant.IsActive = false;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.PublicPageAsync(RestaurantId, null, default));
    }

    [Fact]
    public async Task KeysetPagesAreGlobalWithinRestaurantAndDraftsDoNotLeak()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        for (var index = 0; index < 33; index++)
        {
            var row = await f.Service.CreateAsync(RestaurantId, Request(), default);
            await f.Service.SetPublishedAsync(RestaurantId, row.Id, new(1), true, default);
        }
        await f.Service.CreateAsync(RestaurantId, Request(), default);
        var first = await f.Service.PublicPageAsync(RestaurantId, null, default);
        Assert.Equal(30, first.Items.Count);
        Assert.True(first.HasMore);
        var second = await f.Service.PublicPageAsync(RestaurantId, first.NextBeforeId, default);
        Assert.Equal(3, second.Items.Count);
        Assert.False(second.HasMore);
        Assert.Empty(first.Items.Select(row => row.Id).Intersect(second.Items.Select(row => row.Id)));
        var manager = await f.Service.PageAsync(RestaurantId, null, default);
        Assert.Equal(120, manager.Limits.TitleMaxLength);
        Assert.Equal(600, manager.Limits.BodyMaxLength);
        await Assert.ThrowsAsync<BadRequestException>(() => f.Service.PublicPageAsync(RestaurantId, 0, default));
    }

    /// <summary>Hər çağırış üçün yeni sintetik yaratma niyyəti verir; istehsal məzmunu və ya ID-si yoxdur.</summary>
    internal static CampaignCreateRequest Request() => new(Guid.NewGuid(), "Campaign", "Body", null);
}
