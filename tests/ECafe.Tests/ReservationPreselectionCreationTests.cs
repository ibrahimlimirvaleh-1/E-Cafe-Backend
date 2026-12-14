using ECafe.Application.DTOs.Reservation;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class ReservationArrivalCutoffServiceTests
{
    [Fact]
    public async Task PreselectionCreateUsesDisabledCurrentScalarAfterLockAndDoesNotCreateAReservation()
    {
        var f = new Fixture();
        f.Restaurant.ReservationPreselectionEnabled = true;
        var locked = false;
        f.Restaurants.Setup(repo => repo.AcquireScheduleLockAsync(2, It.IsAny<CancellationToken>()))
            .Callback(() => locked = true).Returns(Task.CompletedTask);
        f.Restaurants.Setup(repo => repo.GetReservationPreselectionEnabledAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => { Assert.True(locked); return false; });
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.CreateReservationAsync(2,
            new CreateReservationRequest { TableId = 3, PeopleCount = 2, ReservedAt = new(f.Cutoff),
                PreselectionItems = [new(10, 1)] }));
        Assert.Equal(ErrorCode.PreselectionDisabled, error.Code);
        Assert.Null(f.Created);
        f.Reservations.Verify(repo => repo.SaveChangesAsync(), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreselectionNullOrEmptyDoesNotChangeTheOrdinaryReservation(bool empty)
    {
        var f = new Fixture();
        var response = await f.Service.CreateReservationAsync(2, new CreateReservationRequest
        { TableId = 3, PeopleCount = 2, ReservedAt = new(f.Cutoff), PreselectionItems = empty ? [] : null });
        Assert.NotNull(f.Created);
        Assert.Equal(11, response.Id);
        f.Restaurants.Verify(repo => repo.GetReservationPreselectionEnabledAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
