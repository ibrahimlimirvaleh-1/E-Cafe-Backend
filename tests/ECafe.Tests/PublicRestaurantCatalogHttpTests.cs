using System.Net;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Api.Security;
using ECafe.Application.Common.Errors;
using ECafe.Application.DTOs.Restaurant.Public;
using ECafe.Application.Features.Queries.Restaurant.Public;
using ECafe.Domain.Exceptions;
using ECafe.Shared.DTOs;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class PublicRestaurantCatalogHttpTests
{
    [Theory]
    [InlineData("MaxDepositAmount=abc")]
    [InlineData("MaxDepositAmount=NaN")]
    [InlineData("MaxDepositAmount=-1")]
    [InlineData("MaxDepositAmount=12%2C5")]
    [InlineData("MaxDepositAmount=10&MaxDepositAmount=20")]
    [InlineData("MaxDepositAmount=&MaxDepositAmount=20")]
    [InlineData("MaxDepositAmount=79228162514264337593543950336")]
    [InlineData("OpenNow=maybe")]
    [InlineData("RestaurantGroupId=1.5")]
    [InlineData("ReservationDate=not-a-date")]
    public async Task InvalidModelBindingIs400BeforeMediator(string query)
    {
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        await using var app = await HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        var response = await client.GetAsync("/api/v1/public/restaurants?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        mediator.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("0.00000000000000000000000000001")]
    [InlineData("1.00000000000000000000000000001")]
    [InlineData("79228162514264337593543950335.1")]
    public async Task LossyDecimalCeilingsAreRejectedBeforeFiltering(string maximum)
    {
        var mediator = new Mock<IMediator>();
        mediator.Setup(value => value.Send(It.IsAny<IRequest<PaginatedList<PublicRestaurantListItemDto>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PaginatedList<PublicRestaurantListItemDto>([], 0, 1, 10));
        await using var app = await HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/v1/public/restaurants?MaxDepositAmount=" + maximum);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AnonymousListBindsEveryFilterAndReturnsDateAndAmountFromRealService()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(value => value.Send(It.IsAny<IRequest<PaginatedList<PublicRestaurantListItemDto>>>(), It.IsAny<CancellationToken>()))
            .Returns((IRequest<PaginatedList<PublicRestaurantListItemDto>> request, CancellationToken token) =>
                new GetPublicRestaurantsQueryHandler(f.Service).Handle((GetPublicRestaurantsQuery)request, token));
        await using var app = await HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        var response = await client.GetAsync("/api/v1/public/restaurants?OpenNow=true&MaxDepositAmount=20&RestaurantGroupId=3001&Search=Catalog&ReservationDate=2026-12-15&PageNumber=1&PageSize=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, body.RootElement.GetProperty("totalCount").GetInt32());
        var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(2001, item.GetProperty("id").GetInt32());
        Assert.Equal("2026-12-15", item.GetProperty("depositDate").GetString());
        Assert.Equal(20m, item.GetProperty("depositAmount").GetDecimal());
        Assert.True(item.GetProperty("isOpen").GetBoolean());
    }

    [Fact]
    public async Task AnonymousGroupsAreAnUnpagedCanonicalArray()
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var mediator = new Mock<IMediator>(MockBehavior.Strict);
        mediator.Setup(value => value.Send(It.IsAny<IRequest<List<PublicRestaurantGroupDto>>>(), It.IsAny<CancellationToken>()))
            .Returns((IRequest<List<PublicRestaurantGroupDto>> request, CancellationToken token) =>
                new GetPublicRestaurantGroupsQueryHandler(f.Service).Handle((GetPublicRestaurantGroupsQuery)request, token));
        await using var app = await HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        var response = await client.GetAsync("/api/v1/public/restaurants/groups");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var group = Assert.Single(body.RootElement.EnumerateArray());
        Assert.Equal(3001, group.GetProperty("id").GetInt32());
        Assert.Equal("Test brand", group.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("0", 1)]
    [InlineData("12.01", 3)]
    [InlineData("12.010000000000000000000000000000000", 3)]
    [InlineData("0.0000000000000000000000000001", 1)]
    [InlineData("79228162514264337593543950335", 5)]
    public async Task EmptyAndZeroMaximumHaveDifferentHttpMeanings(string maximum, int expected)
    {
        await using var f = new PublicRestaurantCatalogFixture();
        await f.SeedAsync();
        var mediator = new Mock<IMediator>();
        mediator.Setup(value => value.Send(It.IsAny<IRequest<PaginatedList<PublicRestaurantListItemDto>>>(), It.IsAny<CancellationToken>()))
            .Returns((IRequest<PaginatedList<PublicRestaurantListItemDto>> request, CancellationToken token) =>
                new GetPublicRestaurantsQueryHandler(f.Service).Handle((GetPublicRestaurantsQuery)request, token));
        await using var app = await HostAsync(mediator.Object);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/v1/public/restaurants?MaxDepositAmount=" + maximum);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expected, body.RootElement.GetProperty("totalCount").GetInt32());
    }

    /// <summary>Yalnız in-process MVC, query binding və public rate-limit tətbiq edir; production Program və konfiqurasiya açılmır.</summary>
    internal static async Task<WebApplication> HostAsync(IMediator mediator)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(mediator);
        builder.Services.AddSingleton<IErrorMessageProvider>(new ErrorMessageProvider());
        builder.Services.AddControllers().AddApplicationPart(typeof(PublicRestaurantController).Assembly);
        builder.Services.AddAuthorization();
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
