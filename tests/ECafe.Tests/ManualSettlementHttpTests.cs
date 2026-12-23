using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Api.Security;
using ECafe.Application.DTOs.Payment;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Application.Services.Localization;
using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ManualSettlementHttpTests
{
    [Theory]
    [InlineData("\"cashAmount\":30,\"cardAmount\":\"0\",\"cashReceivedAmount\":\"50\",\"cashConfirmed\":true,\"cardConfirmed\":false")]
    [InlineData("\"cashAmount\":\"30\",\"cardAmount\":\"0\",\"cashConfirmed\":true,\"cardConfirmed\":false")]
    [InlineData("\"cashAmount\":\"30\",\"cardAmount\":\"0\",\"cashReceivedAmount\":\"50\",\"cardConfirmed\":false")]
    [InlineData("\"cashAmount\":\"30\",\"cardAmount\":\"0\",\"cashReceivedAmount\":\"50\",\"cashConfirmed\":true,\"cardConfirmed\":false,\"isTest\":true")]
    public async Task MissingRequiredFieldsAndNumericMoneyFailBindingBeforeService(string fields)
    {
        var service = new Mock<IManualSettlementService>(MockBehavior.Strict);
        await using var app = await HostAsync(service.Object);
        using var client = app.GetTestClient();
        using var response = await client.PostAsync("/api/v1/table-sessions/1/bill/manual-payments",
            new StringContent("{\"requestId\":\"" + Guid.NewGuid() + "\",\"billFingerprint\":\"" + new string('A', 64) +
                "\",\"expectedRemainingAmount\":\"100.00\"," + fields + "}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExactStringsAndNullableReceivedCashReachRealMvcController()
    {
        RecordManualPaymentRequest? captured = null;
        var service = new Mock<IManualSettlementService>();
        service.Setup(row => row.RecordAsync(1, It.IsAny<RecordManualPaymentRequest>(), It.IsAny<CancellationToken>()))
            .Callback<int, RecordManualPaymentRequest, CancellationToken>((_, request, _) => captured = request)
            .ReturnsAsync(new ManualPaymentReceipt(Guid.NewGuid(), 1, "0.00", "3.70", null, "0.00", "3.70", "0.00", DateTime.UtcNow, [1]));
        await using var app = await HostAsync(service.Object);
        using var client = app.GetTestClient();
        using var response = await client.PostAsync("/api/v1/table-sessions/1/bill/manual-payments",
            new StringContent("{\"requestId\":\"" + Guid.NewGuid() + "\",\"billFingerprint\":\"" + new string('A', 64) +
                "\",\"expectedRemainingAmount\":\"3.70\",\"cashAmount\":\"0\",\"cardAmount\":\"3.70\",\"cashReceivedAmount\":null," +
                "\"cashConfirmed\":false,\"cardConfirmed\":true}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(captured);
        Assert.Equal("3.70", captured.CardAmount);
        Assert.Null(captured.CashReceivedAmount);
        Assert.Contains("\"recordedAmount\":\"3.70\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void PermissionContractAndErrorTranslationsRemainExplicit()
    {
        Assert.Equal("Permission:10", typeof(ManualSettlementController).GetCustomAttribute<HasPermissionAttribute>()!.Policy);
        var entries = new TranslationBootstrap().Snapshot.Entries;
        foreach (var code in new[] { "ManualPaymentInvalid", "ManualPaymentChanged", "ManualPaymentRequestConflict", "ManualPaymentRequestNotFound" })
        {
            var text = entries["api.error." + code];
            TranslationPolicy.ValidateText(text);
            Assert.False(string.IsNullOrWhiteSpace(text.Az));
            Assert.False(string.IsNullOrWhiteSpace(text.En));
            Assert.False(string.IsNullOrWhiteSpace(text.Ru));
        }
    }

    [Fact]
    public void PaymentsUiCopyHasAllThreeLanguagesAndCompatiblePlaceholders()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("payments-reports-ui.server.json", StringComparison.Ordinal)))!;
        using var resource = JsonDocument.Parse(stream);
        var copy = new TranslationBootstrap().Snapshot.Entries;
        Assert.Equal(99, resource.RootElement.EnumerateObject().Count());
        foreach (var expected in resource.RootElement.EnumerateObject())
        {
            var actual = copy[expected.Name];
            TranslationPolicy.ValidateText(actual);
            Assert.Equal(expected.Value.GetProperty("az").GetString(), actual.Az);
            Assert.Equal(expected.Value.GetProperty("en").GetString(), actual.En);
            Assert.Equal(expected.Value.GetProperty("ru").GetString(), actual.Ru);
            Assert.False(string.IsNullOrWhiteSpace(actual.Az));
            Assert.False(string.IsNullOrWhiteSpace(actual.En));
            Assert.False(string.IsNullOrWhiteSpace(actual.Ru));
        }
    }

    /// <summary>Həqiqi MVC JSON binding-i yoxlayır; auth policy testdə açıq bypass edilir, rol/DB təminatı ayrıca service/PG testlərindədir.</summary>
    private static async Task<WebApplication> HostAsync(IManualSettlementService service)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(service);
        builder.Services.AddControllers().AddApplicationPart(typeof(ManualSettlementController).Assembly);
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization(options => options.AddPolicy("Permission:10", policy => policy.RequireAssertion(_ => true)));
        builder.Services.AddEcafeRateLimiting(builder.Configuration);
        var app = builder.Build();
        app.Use((context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("userId", "2")], "test"));
            return next(context);
        });
        app.UseRouting();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
