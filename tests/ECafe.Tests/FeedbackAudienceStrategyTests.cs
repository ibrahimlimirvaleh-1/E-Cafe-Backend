using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Repository;
using ECafe.Application.Services.Feedback;
using ECafe.Domain.Entities;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class FeedbackAudienceStrategyTests
{
    [Theory]
    [InlineData(5, "", "", null, true)]
    [InlineData(5, "5", "", null, true)]
    [InlineData(5, "3", "", null, false)]
    [InlineData(5, "5", "12", null, false)]
    [InlineData(5, "5", "", 12, false)]
    [InlineData(5, "5", "", 0, false)]
    [InlineData(1, "5", "", null, false)]
    [InlineData(2, "5", "", null, false)]
    [InlineData(3, "5", "", null, false)]
    [InlineData(4, "5", "", null, false)]
    [InlineData(6, "5", "", null, false)]
    public async Task FeedbackCustomerStrategyKeepsActualRoleAndEmptyRestaurantBoundary(int globalRole, string selectedRole,
        string selectedRestaurant, int? restaurantId, bool expected)
    {
        var policy = new CustomerFeedbackAudiencePolicy();
        Assert.Equal(expected, await policy.IsAllowedAsync(new FeedbackScope("customer", restaurantId),
            new FeedbackActorContext(12, globalRole, selectedRole, selectedRestaurant), default));
    }

    [Fact]
    public async Task FeedbackStrategiesRejectUnknownAudiencesAndAdminManagerSubstitution()
    {
        var permissions = Mock.Of<IBaseRepository<RolePermission>>();
        IFeedbackAudienceAccessPolicy[] policies = [new CustomerFeedbackAudiencePolicy(),
            new ManagerFeedbackAudiencePolicy(Mock.Of<IUserRestaurantRepository>(), permissions), new PlatformFeedbackAudiencePolicy(permissions)];
        Assert.All(policies, policy => Assert.False(policy.Supports("unknown")));
        Assert.Single(policies, policy => policy.Supports("customer"));
        Assert.Single(policies, policy => policy.Supports("manager"));
        Assert.Single(policies, policy => policy.Supports("support"));
        Assert.Single(policies, policy => policy.Supports("oversight"));
        Assert.False(await policies[1].IsAllowedAsync(new("manager", 12), new(12, 1, "3", "12"), default));
        Assert.False(await policies[2].IsAllowedAsync(new("support"), new(12, 1, "3", "12"), default));
        Assert.False(await policies[2].IsAllowedAsync(new("support", 12), new(12, 1, "1", "12"), default));
    }
}
