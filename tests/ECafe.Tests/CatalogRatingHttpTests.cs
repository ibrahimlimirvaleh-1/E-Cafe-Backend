using System.Net;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Features.Queries.Restaurant.Public;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Shared.DTOs;
using MediatR;
using Microsoft.AspNetCore.TestHost;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class CatalogRatingHttpTests
{
    [Theory]
    [InlineData("MinimumRating=-1")]
    [InlineData("MinimumRating=0")]
    [InlineData("MinimumRating=2")]
    [InlineData("MinimumRating=5")]
    [InlineData("MinimumRating=4.49")]
    [InlineData("MinimumRating=NaN")]
    [InlineData("MinimumRating=4%2C5")]
    [InlineData("MinimumRating=4e0")]
    [InlineData("MinimumRating=4.50000000000000000000000000001")]
    [InlineData("MinimumRating=3.99999999999999999999999999999")]
    [InlineData("MinimumRating=4&MinimumRating=4.5")]
    [InlineData("MinimumRating=&MinimumRating=4")]
    [InlineData("MinimumRating=4.5%20")]
    public async Task InvalidRatingIs400BeforeSendingAnyQuery(string query)
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        await using var app = await PublicRestaurantCatalogHttpTests.HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/v1/public/restaurants?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        mediator.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("MinimumRating=", null)]
    [InlineData("MinimumRating=3", "3")]
    [InlineData("MinimumRating=3.0", "3")]
    [InlineData("minimumRating=4.0", "4")]
    [InlineData("MinimumRating=4.5", "4.5")]
    [InlineData("MinimumRating=4.5000", "4.5")]
    public async Task SupportedThresholdsBindExactlyAndLegacyDateRemainsAvailable(string query, string? expected)
    {
        GetPublicRestaurantsQuery? captured = null;
        var mediator = new Mock<IMediator>();
        mediator.Setup(value => value.Send(It.IsAny<IRequest<PaginatedList<PublicRestaurantListItemDto>>>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<PaginatedList<PublicRestaurantListItemDto>>, CancellationToken>((request, _) => captured = (GetPublicRestaurantsQuery)request)
            .ReturnsAsync(new PaginatedList<PublicRestaurantListItemDto>([], 0, 1, 10));
        await using var app = await PublicRestaurantCatalogHttpTests.HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/v1/public/restaurants?" + query + "&ReservationDate=2030-01-01");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(captured);
        Assert.Equal(expected is null ? (decimal?)null : decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), captured.MinimumRating);
        Assert.Equal(new DateOnly(2030, 1, 1), captured.ReservationDate);
    }

    [Fact]
    public void RatingFilterMessagesHaveAllLanguagesAndValidPlaceholders()
    {
        var entries = new TranslationBootstrap().Snapshot.Entries;
        foreach (var key in new[] { "api.error.CatalogRatingInvalid", "ui.catalogFilters.rating", "ui.catalogFilters.ratingMinimum",
            "ui.catalogFilters.today", "ui.catalogFilters.notApplied", "ui.catalogFilters.closeFilters" })
        {
            TranslationPolicy.ValidateText(entries[key]);
            Assert.False(string.IsNullOrWhiteSpace(entries[key].Az));
            Assert.False(string.IsNullOrWhiteSpace(entries[key].En));
            Assert.False(string.IsNullOrWhiteSpace(entries[key].Ru));
        }
    }
}
