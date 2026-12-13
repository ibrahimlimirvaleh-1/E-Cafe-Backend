using Xunit;

namespace ECafe.Tests;

public sealed class ReservationOrderConversionHistoryTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public async Task EverySaveOverloadRejectsChangingOrDeletingTheLifetimeBinding(int overload, bool delete)
    {
        await using var fixture = new ReservationOrderConversionFixture();
        var body = await fixture.AcceptedAsync();
        await fixture.Service.ConvertAsync(1, 100, body, default);
        var binding = fixture.Db.ReservationOrderConversions.Single();
        if (delete) fixture.Db.ReservationOrderConversions.Remove(binding);
        else binding.RequestId = Guid.NewGuid();

        switch (overload)
        {
            case 0: Assert.Throws<InvalidOperationException>(() => fixture.Db.SaveChanges()); break;
            case 1: Assert.Throws<InvalidOperationException>(() => fixture.Db.SaveChanges(false)); break;
            case 2: await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Db.SaveChangesAsync()); break;
            case 3: await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Db.SaveChangesAsync(false)); break;
        }
    }
}
