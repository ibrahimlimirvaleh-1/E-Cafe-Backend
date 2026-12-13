using System.Net;
using System.Net.Http.Json;
using System.Text;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationOrderConversionHttpTests
{
    [Fact]
    public async Task OnlyWaiterControllerHasConversionPostAndItUsesExistingManageOrdersPermission()
    {
        Assert.Equal("Permission:9", Assert.Single(typeof(WaiterOrderConversionController).GetCustomAttributes(typeof(HasPermissionAttribute), true)
            .Cast<HasPermissionAttribute>()).Policy);
        foreach (var type in new[] { typeof(ReservationOrderConversionController), typeof(RestaurantOrderConversionController) })
            Assert.Empty(type.GetMethods().SelectMany(row => row.GetCustomAttributes(typeof(HttpPostAttribute), true)));
        var service = new Mock<IReservationOrderConversionService>();
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        using var response = await client.PostAsJsonAsync("/api/v1/restaurants/1/service/reservations/100/order-conversion",
            new CreateReservationOrderConversionRequest(Guid.NewGuid(), 77, 2, 1, 1, 1));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(service.Invocations);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"requestId\":null}")]
    [InlineData("{\"requestId\":\"00000000-0000-0000-0000-000000000001\",\"expectedTableSessionId\":77,\"expectedSelectionRevision\":2,\"offerId\":1,\"expectedOfferRevision\":1,\"consentId\":1,\"price\":0}")]
    public async Task StrictJsonCannotIntroduceMoneyOrLoseTheServerBaseline(string json)
    {
        var service = new Mock<IReservationOrderConversionService>();
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "4");
        using var response = await client.PostAsync("/api/v1/restaurants/1/service/reservations/100/order-conversion", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(service.Invocations);
    }

    [Fact]
    public async Task CustomerContextIsNoStoreReadOnlyAndDoesNotCreateAnOrder()
    {
        var service = new Mock<IReservationOrderConversionService>();
        service.Setup(row => row.GetAsync(100, null, ReservationOfferAudience.Customer, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReservationOrderConversionContext(100, 1, null, false, "ConversionUnavailable", null, null, false));
        await using var app = await Host(service.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "5");
        using var response = await client.GetAsync("/api/v1/reservations/100/order-conversion");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.False((await response.Content.ReadFromJsonAsync<ReservationOrderConversionContext>())!.CanConvert);
        service.Verify(row => row.ConvertAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CreateReservationOrderConversionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void AllConversionErrorsAreLocalizedWithoutTechnicalFallback(string language)
    {
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        foreach (var code in new[] { "ConversionRequestInvalid", "ConversionUnavailable", "ConversionConsentChanged", "ConversionRequestConflict", "ConversionRequestNotFound", "ConversionResultUnavailable" })
        {
            Assert.False(string.IsNullOrWhiteSpace(messages["api.error." + code]));
            Assert.DoesNotContain(code, messages["api.error." + code], StringComparison.Ordinal);
        }
    }

    /// <summary>Yalniz in-process HTTP binding/no-store testi ucundur; fixture policy mock-u actual live scope testlerini evez etmir.</summary>
    private static async Task<WebApplication> Host(IReservationOrderConversionService service)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(service);
        builder.Services.AddControllers().AddApplicationPart(typeof(WaiterOrderConversionController).Assembly);
        builder.Services.AddAuthentication("fixture").AddScheme<AuthenticationSchemeOptions, ReservationSelectionTestAuthentication>("fixture", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("Permission:" + (int)PermissionCode.ManageOrders, policy => policy.RequireAuthenticatedUser()));
        var app = builder.Build();
        app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
