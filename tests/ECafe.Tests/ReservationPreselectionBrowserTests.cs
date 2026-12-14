using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.DTOs.Reservation.Conversion;
using ECafe.Application.Routes;
using ECafe.Application.Services.Payments.Abstract;
using ECafe.Application.Services.Payments;
using ECafe.Application.Services.Reservation.Abstract;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;
using Routes = ECafe.Application.Routes.Routes;

namespace ECafe.Tests;

public sealed partial class OrderStockPostgresTests
{
    [PreselectionBrowserFact]
    public async Task PreselectionDRealBrowserUsesFreshReservationAndSettlesOneConvertedOrder()
    {
        var script = Path.GetFullPath(Environment.GetEnvironmentVariable("ECAFE_D_BROWSER_SCRIPT")!);
        Assert.True(System.IO.File.Exists(script));
        await using var database = await PreselectionDDatabaseAsync();
        var runId = Guid.NewGuid().ToString("D");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers["X-Ecafe-D-Run"] != runId) { http.Response.StatusCode = 403; return; }
            http.Response.Headers.CacheControl = "no-store";
            try { await next(); }
            catch (BaseException error)
            {
                http.Response.StatusCode = error.StatusCode;
                await http.Response.WriteAsJsonAsync(new { code = error.Code.ToString(), message = error.Message, errorCode = (int)error.Code });
            }
            catch (JsonException) { http.Response.StatusCode = 400; }
        });
        await using var proof = database.Context();
        var databaseName = proof.Database.GetDbConnection().Database;
        var reservedAt = DateTimeOffset.UtcNow.AddMinutes(15);
        app.MapGet("/__ecafe_d__/fixture", () => new { runId, isolated = true, databaseName,
            restaurantId = 1001, tableId = 1001, peopleCount = 2, reservedAt, itemIds = new[] { 1001 },
            actors = new { customer = DActor(1001, 5), waiter = DActor(1003, 4), manager = DActor(1004, 3), kitchen = DActor(1002, 6) } });
        MapDBrowserRoutes(app, database);
        await app.StartAsync();
        try
        {
            var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("ECAFE_D_NODE") ?? "node") { UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8 };
            info.ArgumentList.Add(script);
            info.Environment["ECAFE_D_API_URL"] = Assert.Single(app.Urls);
            info.Environment["ECAFE_D_RUN_ID"] = runId;
            using var runner = Process.Start(info)!;
            var output = runner.StandardOutput.ReadToEndAsync();
            var errors = runner.StandardError.ReadToEndAsync();
            try { await runner.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(8)); }
            catch { runner.Kill(entireProcessTree: true); await runner.WaitForExitAsync(); throw; }
            Assert.True(runner.ExitCode == 0, (await output) + Environment.NewLine + (await errors));
            await using var read = database.Context();
            Assert.Single(await read.Reservations.ToListAsync());
            Assert.Single(await read.ReservationOrderConversions.ToListAsync());
            Assert.Single(await read.Orders.ToListAsync());
            Assert.NotNull((await read.TableSessions.SingleAsync()).ClosedAt);
            Assert.Equal(0, (await DBilling(read).GetAsync((await read.TableSessions.SingleAsync()).Id, default)).RemainingAmount);
            Assert.All(await read.Payments.ToListAsync(), payment => Assert.True(payment.IsTest));
            Assert.Single(await read.InventoryMovements.ToListAsync());
            Assert.Equal(0, (await read.InventoryItems.SingleAsync()).QuantityReserved);
        }
        finally { await app.StopAsync(); }
    }

    /// <summary>Fixture proof yalniz bu testin DB actor/sessiya identifikatorlarini verir, real credential yoxdur.</summary>
    private static object DActor(int id, int role) => new { userId = id, roleId = role, sessionId = DDevice(id), sessionVersion = 1 };

    /// <summary>Production route sabitlerini test-only HTTP facade-da real A/B/C/rezervasiya/mətbəx/billing xidmetlerine baglayir.</summary>
    private static void MapDBrowserRoutes(WebApplication app, Database f)
    {
        DMap(app, f, "GET", Routes.PublicRestaurant.GetMenu, async (h, db) => await DPublicRestaurants(db).GetPublicRestaurantMenuAsync(DId(h, "restaurantId")));
        DMap(app, f, "GET", Routes.PublicRestaurant.GetRestaurant, async (h, db) => await DPublicRestaurants(db).GetPublicRestaurantProfileAsync(DId(h, "restaurantId")));
        DMap(app, f, "GET", Routes.PublicRestaurant.CheckTableAvailability, async (h, db) => await DTables(db).CheckAvailabilityAsync(DId(h, "restaurantId"), DateTimeOffset.Parse(h.Request.Query["reservedAt"]!)));
        DMap(app, f, "GET", "api/v1/public/restaurants/{restaurantId:int}/reservation-preselection", async (h, db) => await DSettings(db).GetPublicAsync(DId(h, "restaurantId"), default));
        DMap(app, f, "GET", "api/v1/restaurants/{restaurantId:int}/reservation-preselection", async (h, db) => await DSettings(db).GetAsync(DId(h, "restaurantId"), default), "manager");
        DMap(app, f, "PUT", "api/v1/restaurants/{restaurantId:int}/reservation-preselection", async (h, db) => await DSettings(db).SetAsync(DId(h, "restaurantId"), await DBody<SetPreselectionSettingRequest>(h), default), "manager");
        DMap(app, f, "POST", Routes.Reservation.Create, async (h, db) => await DReservations(db).CreateReservationAsync(DId(h, "restaurantId"), await DBody<CreateReservationRequest>(h)), "customer");
        DMap(app, f, "GET", Routes.Reservation.GetById, async (h, db) => await DReservations(db).GetReservationByIdAsync(DId(h, "reservationId")), "customer");
        DMap(app, f, "GET", Routes.Reservation.GetHistory, async (h, db) => await DReservations(db).GetReservationHistoryAsync(DId(h, "reservationId")), "customer");
        DMap(app, f, "GET", Routes.ReservationRefund.GetRefund, async (h, db) => await DRefund(db).GetMyByReservationAsync(DId(h, "reservationId")), "customer");
        DMap(app, f, "GET", "api/v1/public/reservations/{reservationId:int}/schedule-offer", async (h, db) => await DSchedule(db).GetCustomerOfferAsync(DId(h, "reservationId"), default), "customer");
        DMap(app, f, "GET", "api/v1/workflows/{flowCode}/actions", async (h, db) => await DWorkflow(db).GetAvailableActionsAsync(h.Request.RouteValues["flowCode"]!.ToString()!,
            DQueryId(h, "statusId") ?? 0, DQueryId(h, "restaurantId"), DQueryId(h, "entityId")), "customer");
        DMap(app, f, "GET", "api/v1/public/reservations/{reservationId:int}/late-arrival", async (h, db) => await DArrival(db).GetOptionsAsync(DId(h, "reservationId"), default), "customer");
        DMap(app, f, "GET", "api/v1/restaurants/{restaurantId:int}/reservations/{reservationId:int}/preselection", async (h, db) => await SelectionService(db, DAccessor(1004)).GetAsync(DId(h, "reservationId"), DId(h, "restaurantId"), default), "manager");
        DMap(app, f, "GET", "api/v1/reservations/{reservationId:int}/preselection", async (h, db) => await SelectionService(db).GetAsync(DId(h, "reservationId"), null, default), "customer");
        DMap(app, f, "PUT", "api/v1/reservations/{reservationId:int}/preselection", async (h, db) => await SelectionService(db).SaveAsync(DId(h, "reservationId"), await DBody<SaveReservationSelectionRequest>(h), default), "customer");
        DMap(app, f, "GET", "api/v1/reservations/{reservationId:int}/preselection/history", async (h, db) => await SelectionService(db).HistoryAsync(DId(h, "reservationId"), null, 1, 20, default), "customer");
        DMap(app, f, "GET", "api/v1/restaurants/{restaurantId:int}/reservations/preselection-requests/{requestId:guid}", async (h, db) => await SelectionService(db).GetCreationAsync(DId(h, "restaurantId"), DGuid(h), default), "customer");
        DMap(app, f, "GET", "api/v1/reservations/{reservationId:int}/preselection/requests/{requestId:guid}", async (h, db) => await SelectionService(db).GetRequestAsync(DId(h, "reservationId"), DGuid(h), default), "customer");
        DMap(app, f, "POST", Routes.ReservationFlow.MarkArrived, async (h, db) => await DReservations(db, 1003).MarkArrivalAsync(DId(h, "restaurantId"), DId(h, "reservationId")), "waiter");
        DMap(app, f, "POST", Routes.ReservationFlow.CheckIn, async (h, db) => await DReservations(db, 1003).CheckInReservationAsync(DId(h, "restaurantId"), DId(h, "reservationId")), "waiter");
        DMap(app, f, "POST", Routes.TableSessionFlow.CompleteOwnReservation, async (h, db) => await DReservations(db, 1003).CompleteOwnReservationAsync(DId(h, "restaurantId"), DId(h, "reservationId")), "waiter");
        DMap(app, f, "GET", ReservationProductOfferRoutes.Context, async (h, db) => await ProductOfferService(db).GetAsync(DId(h, "reservationId"), null, ReservationOfferAudience.Customer, default), "customer");
        DMap(app, f, "POST", ReservationProductOfferRoutes.Quotes, async (h, db) => await ProductOfferService(db).QuoteAsync(DId(h, "reservationId"), await DBody<CreateReservationProductQuoteRequest>(h), default), "customer");
        DMap(app, f, "POST", ReservationProductOfferRoutes.Consents, async (h, db) => await ProductOfferService(db).AcceptAsync(DId(h, "reservationId"), await DBody<AcceptReservationProductOfferRequest>(h), default), "customer");
        DMap(app, f, "GET", ReservationProductOfferRoutes.QuoteRequest, async (h, db) => await ProductOfferService(db).QuoteRequestAsync(DId(h, "reservationId"), DGuid(h), default), "customer");
        DMap(app, f, "GET", ReservationProductOfferRoutes.ConsentRequest, async (h, db) => await ProductOfferService(db).ConsentRequestAsync(DId(h, "reservationId"), DGuid(h), default), "customer");
        DMap(app, f, "GET", ReservationProductOfferRoutes.History, async (h, db) => await ProductOfferService(db).HistoryAsync(DId(h, "reservationId"), null, ReservationOfferAudience.Customer, 1, 20, default), "customer");
        DMap(app, f, "GET", ReservationProductOfferRoutes.WaiterContext, async (h, db) => await ProductOfferService(db, requestAccessor: DAccessor(1003)).GetAsync(DId(h, "reservationId"), DId(h, "restaurantId"), ReservationOfferAudience.AssignedWaiter, default), "waiter");
        DMap(app, f, "GET", ReservationOrderConversionRoutes.Customer, async (h, db) => await ConversionService(db, requestAccessor: DAccessor(1001)).GetAsync(DId(h, "reservationId"), null, ReservationOfferAudience.Customer, default), "customer");
        DMap(app, f, "GET", ReservationOrderConversionRoutes.Waiter, async (h, db) => await ConversionService(db).GetAsync(DId(h, "reservationId"), DId(h, "restaurantId"), ReservationOfferAudience.AssignedWaiter, default), "waiter");
        DMap(app, f, "POST", ReservationOrderConversionRoutes.Waiter, async (h, db) => await ConversionService(db).ConvertAsync(DId(h, "restaurantId"), DId(h, "reservationId"), await DBody<CreateReservationOrderConversionRequest>(h), default), "waiter");
        DMap(app, f, "GET", ReservationOrderConversionRoutes.Request, async (h, db) => await ConversionService(db).GetRequestAsync(DId(h, "restaurantId"), DId(h, "reservationId"), DGuid(h), default), "waiter");
        DMap(app, f, "GET", Routes.TableSession.GetMyOpenSession, async (h, db) => await DSessions(db).GetMyOpenSessionAsync(DId(h, "restaurantId"), DId(h, "tableSessionId")), "waiter");
        DMap(app, f, "GET", Routes.Order.GetForSession, async (h, db) => await DOrders(db).GetForSessionAsync(DId(h, "restaurantId"), DId(h, "tableSessionId"), new(1, 20)), "waiter");
        DMap(app, f, "GET", Routes.Order.GetById, async (h, db) => await DOrders(db).GetByIdAsync(DId(h, "restaurantId"), DId(h, "tableSessionId"), DId(h, "orderId")), "waiter");
        DMap(app, f, "POST", Routes.OrderFlow.SendToKitchen, async (h, db) => await ConversionKitchen(db).SendAsync(DId(h, "restaurantId"), DId(h, "tableSessionId"), DId(h, "orderId")), "waiter");
        DMap(app, f, "POST", Routes.OrderFlow.MarkServed, async (h, db) => await DOrders(db).MarkServedAsync(DId(h, "restaurantId"), DId(h, "tableSessionId"), DId(h, "orderId")), "waiter");
        DMap(app, f, "POST", Routes.KitchenFlow.Accept, async (h, db) => await Service(db).AcceptAsync(DId(h, "restaurantId"), DId(h, "orderId")), "kitchen");
        DMap(app, f, "POST", Routes.KitchenFlow.StartPreparing, async (h, db) => await Service(db).StartPreparingAsync(DId(h, "restaurantId"), DId(h, "orderId")), "kitchen");
        DMap(app, f, "POST", Routes.KitchenFlow.MarkReady, async (h, db) => await Service(db).MarkReadyAsync(DId(h, "restaurantId"), DId(h, "orderId")), "kitchen");
        DMap(app, f, "GET", Routes.Payment.SessionBill, async (h, db) => await DBilling(db, DReader(h)).GetAsync(DId(h, "tableSessionId"), default));
        DMap(app, f, "POST", Routes.Payment.SessionBillCheckout, async (h, db) => await DBilling(db).CheckoutAsync(DId(h, "tableSessionId"), h.Request.Headers["Idempotency-Key"]!, default), "customer");
        DMap(app, f, "POST", Routes.Payment.SessionBillTestOutcome, async (h, db) => await DBilling(db).SimulateAsync(DId(h, "tableSessionId"), DId(h, "paymentId"), Enum.Parse<ProviderOperationStatus>((await DBody<JsonElement>(h)).GetProperty("outcome").GetString()!), default), "customer");
        DMap(app, f, "GET", Routes.Payment.Capabilities, (h, db) => Task.FromResult<object?>(new ECafe.Application.Services.Payments.Concrete.PaymentRuntime(
            Microsoft.Extensions.Options.Options.Create(new ECafe.Application.Services.Payments.PaymentOptions()), new("Testing")).GetCapabilities()));
    }

    /// <summary>Her HTTP istegine ayri real DB context verir; fixture rolunu acik listeden secip raw credential veya prod host kullanmaz.</summary>
    private static void DMap(WebApplication app, Database f, string method, string route,
        Func<HttpContext, ECafeDbContext, Task<object?>> handler, string? actor = null)
        => app.MapMethods("/" + route, [method], async (HttpContext http) =>
        {
            if (actor is not null && http.Request.Headers["X-Ecafe-D-Actor"] != actor)
                return Results.StatusCode(403);
            await using var db = f.Context();
            var value = await handler(http, db);
            return value is null ? Results.NoContent() : Results.Json(new { data = value });
        });

    /// <summary>Production strict DTO atributlarini istifade ederek request-i JSON-dan oxuyur.</summary>
    private static async Task<T> DBody<T>(HttpContext http) => (await http.Request.ReadFromJsonAsync<T>())!;

    /// <summary>Route-deki identifikatoru yalniz server binding-den oxuyur.</summary>
    private static int DId(HttpContext h, string key) => int.Parse(h.Request.RouteValues[key]!.ToString()!, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Recovery UUID-ni yeni niyyet yaratmadan route-den qaytarir.</summary>
    private static Guid DGuid(HttpContext h) => Guid.Parse(h.Request.RouteValues["requestId"]!.ToString()!);

    /// <summary>Yan panelde customer ve mesul waiter-i eyni real billing icaze yoxlamasina baglayir.</summary>
    private static int DReader(HttpContext h) => h.Request.Headers["X-Ecafe-D-Actor"].ToString() switch
    { "customer" => 1001, "waiter" => 1003, "manager" => 1004, "kitchen" => 1002, _ => throw new ECafe.Application.Common.Exceptions.ForbiddenException(ErrorCode.AccessDenied) };

    /// <summary>Workflow query identifikatorunu null ve reqem hallarinda ayri saxlayir.</summary>
    private static int? DQueryId(HttpContext h, string name) => int.TryParse(h.Request.Query[name], out var id) ? id : null;
}
