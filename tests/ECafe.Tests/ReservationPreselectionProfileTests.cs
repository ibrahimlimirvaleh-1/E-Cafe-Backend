using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Shared.Http;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationPreselectionProfileTests
{
    [Theory]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    [InlineData("6")]
    public async Task SelectedStaffProfileCannotUseCustomerSelectionReadWriteOrCreation(string role)
    {
        await using var fixture = new ReservationSelectionFixture();
        fixture.Db.Restaurants.Single().ReservationPreselectionEnabled = true;
        await fixture.Db.SaveChangesAsync();
        fixture.Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = role;
        var request = new CreateReservationRequest { TableId = 1, PeopleCount = 2,
            ReservedAt = DateTimeOffset.UtcNow.AddHours(1), PreselectionRequestId = Guid.NewGuid(),
            PreselectionItems = [new(10, 1, null)] };

        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.GetAsync(100, null, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.SaveAsync(100,
            new(Guid.NewGuid(), 1, [new(10, 1, null)]), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.LockCreationAsync(request, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => fixture.Service.FindCreationAsync(1, request, default));
        Assert.Single(fixture.Db.ReservationSelectionRevisions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("5")]
    public async Task CustomerProfileAndLegacyMissingProfileRemainCompatible(string role)
    {
        await using var fixture = new ReservationSelectionFixture();
        fixture.Db.Restaurants.Single().ReservationPreselectionEnabled = true;
        await fixture.Db.SaveChangesAsync();
        fixture.Http.Request.Headers[RequestHeaderNames.ActiveRoleId] = role;
        var result = await fixture.Service.GetAsync(100, null, default);
        Assert.True(result.CanCreateSelection);
        Assert.Equal("edit", result.Mode);
    }
}
