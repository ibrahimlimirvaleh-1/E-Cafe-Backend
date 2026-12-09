using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationSelectionHttpTests
{
    [Fact]
    public async Task CustomerGetUsesThePublishedRouteAndCannotBeCached()
    {
        var service = new Mock<IReservationSelectionService>();
        service.Setup(row => row.GetAsync(100, null, It.IsAny<CancellationToken>())).ReturnsAsync(Selection());
        await using var app = await HostAsync(service.Object);
        using var client = Customer(app);
        using var response = await client.GetAsync("/api/v1/reservations/100/preselection");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var body = await response.Content.ReadFromJsonAsync<ReservationSelectionResponse>();
        Assert.Equal(100, body!.ReservationId);
        Assert.Equal(1, body.Revision);
        Assert.False(body.CanCreateSelection);
        service.Verify(row => row.GetAsync(100, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("2", HttpStatusCode.Forbidden)]
    [InlineData("3", HttpStatusCode.Forbidden)]
    [InlineData("4", HttpStatusCode.Forbidden)]
    [InlineData("6", HttpStatusCode.Forbidden)]
    public async Task CustomerEndpointsDoNotExposeDataToOtherProfiles(string? role, HttpStatusCode expected)
    {
        var service = new Mock<IReservationSelectionService>();
        await using var app = await HostAsync(service.Object);
        using var client = app.GetTestClient();
        if (role is not null) client.DefaultRequestHeaders.Add("X-Fixture-Role", role);
        using var response = await client.GetAsync("/api/v1/reservations/100/preselection");
        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(service.Invocations);
    }

    [Theory]
    [InlineData("{\"items\":[]}")]
    [InlineData("{\"requestId\":\"00000000-0000-0000-0000-000000000001\",\"expectedRevision\":1,\"items\":[],\"ready\":true}")]
    [InlineData("{\"requestId\":\"00000000-0000-0000-0000-000000000001\",\"expectedRevision\":1,\"items\":[{\"itemId\":10,\"quantity\":1.5}]}")]
    public async Task MalformedBodyNeverReachesTheWriter(string json)
    {
        var service = new Mock<IReservationSelectionService>();
        await using var app = await HostAsync(service.Object);
        using var client = Customer(app);
        using var response = await client.PutAsync("/api/v1/reservations/100/preselection", new StringContent(json, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(service.Invocations);
    }

    [Fact]
    public async Task UpdateForwardsTheSameRequestKeyRevisionAndExplicitEmptySelection()
    {
        var requestId = Guid.NewGuid();
        var service = new Mock<IReservationSelectionService>();
        service.Setup(row => row.SaveAsync(100, It.IsAny<SaveReservationSelectionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReservationSelectionSaveResponse(requestId, 2, Selection() with { Revision = 2, Items = [] }));
        await using var app = await HostAsync(service.Object);
        using var client = Customer(app);
        using var response = await client.PutAsJsonAsync("/api/v1/reservations/100/preselection", new SaveReservationSelectionRequest(requestId, 1, []));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        service.Verify(row => row.SaveAsync(100, It.Is<SaveReservationSelectionRequest>(request => request.RequestId == requestId &&
            request.ExpectedRevision == 1 && request.Items.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>API controller/binding/auth pipeline-ni yalniz in-process TestServer-de acir; Program, konfiqurasiya ve DB islemir.</summary>
    private static async Task<WebApplication> HostAsync(IReservationSelectionService service)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(service);
        builder.Services.AddControllers().AddApplicationPart(typeof(ReservationSelectionController).Assembly);
        builder.Services.AddAuthentication("fixture").AddScheme<AuthenticationSchemeOptions, ReservationSelectionTestAuthentication>("fixture", _ => { });
        builder.Services.AddAuthorization();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    /// <summary>Her HTTP sinaq clientine yalniz saxta customer profili verir; real JWT ve acar istifade etmir.</summary>
    private static HttpClient Customer(WebApplication app)
    {
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "5");
        return client;
    }

    /// <summary>Contract ucun saxta read-only metadatasi verir; canli qeydin surati deyil.</summary>
    private static ReservationSelectionResponse Selection()
        => new(100, 1, 1, true, "reduceOnly", "PreselectionDisabled", true, false, false, 500,
            [new(10, "Latte", 12, 1, "note", false, 12)], 12, DateTime.UtcNow);
}
