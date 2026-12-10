using System.Net;
using System.Net.Http.Json;
using System.Text;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Application.Services.Localization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationProductOfferHttpTests
{
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("1", HttpStatusCode.Forbidden)]
    [InlineData("2", HttpStatusCode.Forbidden)]
    [InlineData("3", HttpStatusCode.Forbidden)]
    [InlineData("4", HttpStatusCode.Forbidden)]
    [InlineData("6", HttpStatusCode.Forbidden)]
    public async Task ConsentCannotBePostedByAnonymousOrStaff(string? role, HttpStatusCode expected)
    {
        var service = new Mock<IReservationProductOfferService>();
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        if (role is not null) client.DefaultRequestHeaders.Add("X-Fixture-Role", role);
        using var result = await client.PostAsJsonAsync("/api/v1/reservations/100/arrival-offer/consents",
            new AcceptReservationProductOfferRequest(Guid.NewGuid(), 1, 1, true));
        Assert.Equal(expected, result.StatusCode);
        Assert.Empty(service.Invocations);
    }

    [Theory]
    [InlineData("{\"accepted\":true}")]
    [InlineData("{\"requestId\":\"00000000-0000-0000-0000-000000000001\",\"offerId\":1,\"expectedOfferRevision\":1,\"accepted\":true,\"actorUserId\":3}")]
    [InlineData("{\"requestId\":\"00000000-0000-0000-0000-000000000001\",\"offerId\":1,\"expectedOfferRevision\":1.5,\"accepted\":true}")]
    public async Task StrictConsentBindingCannotIntroduceActorPriceOrFractionalRevisions(string json)
    {
        var service = new Mock<IReservationProductOfferService>();
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "5");
        using var result = await client.PostAsync("/api/v1/reservations/100/arrival-offer/consents", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Empty(service.Invocations);
    }

    [Fact]
    public async Task ContextAndHistoryRoutesAreReadOnlyAndNoStore()
    {
        var service = new Mock<IReservationProductOfferService>();
        service.Setup(row => row.GetAsync(100, null, ReservationOfferAudience.Customer, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReservationProductOfferContext(100, 1, 0, false, false, false, false, false, "ProductOfferArrivalRequired", null, null, false));
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "5");
        using var result = await client.GetAsync("/api/v1/reservations/100/arrival-offer");
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.True(result.Headers.CacheControl!.NoStore);
        var body = await result.Content.ReadFromJsonAsync<ReservationProductOfferContext>();
        Assert.False(body!.CanConsent);
        Assert.Null(body.Offer);
        foreach (var type in new[] { typeof(RestaurantProductOfferController), typeof(WaiterProductOfferController) })
            Assert.Empty(type.GetMethods().SelectMany(method => method.GetCustomAttributes(typeof(HttpPostAttribute), true)));
    }

    [Fact]
    public async Task QuoteForwardsExactUuidBaselineAndOnlyExcludedIds()
    {
        var service = new Mock<IReservationProductOfferService>();
        var id = Guid.NewGuid();
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "5");
        using var result = await client.PostAsJsonAsync("/api/v1/reservations/100/arrival-offer/quotes",
            new CreateReservationProductQuoteRequest(id, 2, 1, [10]));
        service.Verify(row => row.QuoteAsync(100, It.Is<CreateReservationProductQuoteRequest>(body =>
            body.RequestId == id && body.ExpectedSelectionRevision == 2 && body.ExpectedOfferRevision == 1 &&
            body.ExcludedItemIds.Count == 1 && body.ExcludedItemIds[0] == 10), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void AllOfferErrorsAreLocalized(string language)
    {
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        foreach (var error in new[] { "ProductOfferRequestInvalid", "ProductOfferArrivalRequired", "ProductOfferUnavailable", "ProductOfferChanged",
                     "ProductOfferRequestConflict", "ProductOfferRequestNotFound", "ProductOfferEmpty", "ProductOfferAlreadyConsented" })
        {
            Assert.False(string.IsNullOrWhiteSpace(messages["api.error." + error]));
            Assert.DoesNotContain(error, messages["api.error." + error], StringComparison.Ordinal);
        }
    }

    /// <summary>Yalniz in-process MVC/auth/binding pipeline-ni isledir; Program, DB ve xarici servis yoxdur.</summary>
    private static async Task<WebApplication> Host(IReservationProductOfferService service)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(service);
        builder.Services.AddControllers().AddApplicationPart(typeof(ReservationProductOfferController).Assembly);
        builder.Services.AddAuthentication("fixture").AddScheme<AuthenticationSchemeOptions, ReservationSelectionTestAuthentication>("fixture", _ => { });
        builder.Services.AddAuthorization();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
