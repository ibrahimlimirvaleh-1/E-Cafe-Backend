using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.Order;
using ECafe.Application.DTOs.TableSession;
using ECafe.Application.Features.Commands.Order;
using ECafe.Application.Features.Commands.TableSession;
using ECafe.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Tests;

public sealed class OptionalServiceInputsHttpTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ItemCancellationMvcAcceptsOmittedNullBlankAndExistingReasonForBothActors(bool customer)
    {
        var mediator = new Mock<IMediator>();
        CancelOrderItemsRequest? captured = null;
        if (customer)
            mediator.Setup(row => row.Send(It.IsAny<CancelCustomerOrderItemsCommand>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<CustomerSessionOrderResponse>, CancellationToken>((command, _) => captured = ((CancelCustomerOrderItemsCommand)command).Body)
                .ReturnsAsync((CustomerSessionOrderResponse)null!);
        else
            mediator.Setup(row => row.Send(It.IsAny<CancelWaiterOrderItemsCommand>(), It.IsAny<CancellationToken>()))
                .Callback<IRequest<SessionOrderResponse>, CancellationToken>((command, _) => captured = ((CancelWaiterOrderItemsCommand)command).Body)
                .ReturnsAsync((SessionOrderResponse)null!);
        await using var app = await Host(mediator.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", customer ? "5" : "4");
        foreach (var (include, reason) in new (bool, string?)[] { (false, null), (true, null), (true, ""), (true, "  \t"), (true, "Existing reason") })
        {
            captured = null;
            var body = ItemBody();
            if (include) body["reason"] = reason;
            using var response = await client.PostAsJsonAsync(Path(customer ? ApiRoutes.CustomerOrder.CancelItems : ApiRoutes.OrderFlow.CancelItems), body);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.NotNull(captured);
            Assert.Equal(reason, captured.Reason);
            Assert.Equal(1, Assert.Single(captured.Items).Quantity);
        }
        Assert.Equal(5, mediator.Invocations.Count);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task WalkInMvcDefaultsOmittedConsentToFalseAndPassesActualCheckedValue(bool? consent, bool expected)
    {
        var mediator = new Mock<IMediator>();
        OpenWalkInTableSessionRequest? captured = null;
        mediator.Setup(row => row.Send(It.IsAny<OpenWalkInTableSessionCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<WaiterTableSessionResponse>, CancellationToken>((command, _) => captured = ((OpenWalkInTableSessionCommand)command).Body)
            .ReturnsAsync((WaiterTableSessionResponse)null!);
        await using var app = await Host(mediator.Object);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "4");
        var body = new JsonObject { ["requestId"] = Guid.NewGuid().ToString(), ["tableId"] = 1, ["peopleCount"] = 2,
            ["expectedMustVacateAt"] = "2026-12-21T20:00:00Z" };
        if (consent.HasValue) body["customerConsent"] = consent.Value;
        using var response = await client.PostAsJsonAsync(Path(ApiRoutes.TableSessionFlow.OpenWalkIn), body);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(captured);
        Assert.Equal(expected, captured.CustomerConsent);
    }

    [Fact]
    public async Task OptionalInputsDoNotWeakenAuthenticationOrAcceptNonStringReasons()
    {
        var mediator = new Mock<IMediator>();
        await using var app = await Host(mediator.Object);
        using var client = app.GetTestClient();
        using (var response = await client.PostAsJsonAsync(Path(ApiRoutes.OrderFlow.CancelItems), ItemBody()))
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        client.DefaultRequestHeaders.Add("X-Fixture-Role", "4");
        var body = ItemBody(); body["reason"] = true;
        using (var response = await client.PostAsJsonAsync(Path(ApiRoutes.OrderFlow.CancelItems), body))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using (var response = await client.PostAsJsonAsync(Path(ApiRoutes.CustomerOrder.CancelItems), ItemBody()))
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(mediator.Invocations);
    }

    /// <summary>Yalnız transport binding üçün qiymət və actor sahələri olmayan sintetik məhsul seçimini qurur.</summary>
    private static JsonObject ItemBody() => new()
    {
        ["requestId"] = Guid.NewGuid().ToString(),
        ["items"] = new JsonArray(new JsonObject { ["orderItemId"] = 1, ["quantity"] = 1 })
    };

    /// <summary>Həqiqi route sabitlərinin ID placeholder-lərini lokal sınağın eyni obyektləri ilə əvəz edir.</summary>
    private static string Path(string template) => "/" + template.Replace("{restaurantId:int}", "1")
        .Replace("{tableSessionId:int}", "1").Replace("{orderId:int}", "1");

    /// <summary>İstehsal MVC/binding qatını in-process açır; fixture auth və mediator real JWT, servis, DB və provider testi deyil.</summary>
    private static async Task<WebApplication> Host(IMediator mediator)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(mediator);
        builder.Services.AddControllers().AddApplicationPart(typeof(OrderFlowController).Assembly);
        builder.Services.AddAuthentication("fixture").AddScheme<AuthenticationSchemeOptions, ReservationSelectionTestAuthentication>("fixture", _ => { });
        builder.Services.AddAuthorization(options => options.AddPolicy("Permission:" + (int)PermissionCode.ManageOrders, policy => policy.RequireAuthenticatedUser()));
        var app = builder.Build();
        app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
