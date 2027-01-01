using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Application.Features.Dashboard;
using ECafe.Application.Services.Dashboard.Abstract;
using ECafe.Application.Services.Dashboard.Concrete;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.Dashboard;
using ECafe.Infrastructure.Repositories.RestaurantContract;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using StatusType = ECafe.Domain.Enums.StatusType;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task PackageReportWindowsHttpUsesExactHoursForOwnerReportAndCsv()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var first = new DateTime(2026, 12, 31, 15, 32, 19, DateTimeKind.Utc).AddTicks(8_812_040);
        var gap = new DateTime(2026, 12, 31, 15, 50, 53, DateTimeKind.Utc).AddTicks(7_658_820);
        var resume = new DateTime(2027, 1, 1, 8, 30, 31, DateTimeKind.Utc).AddTicks(8_265_180);
        var end = new DateTime(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        int firstOrder, resumedOrder, gapProduct;
        await using (var db = fixture.Context())
        {
            var catalog = PackageCatalogFor(db);
            var pro = await catalog.CreateAsync(new("Window reports fixture", null, ["reports"], false, 169m), default);
            var baseOnly = await catalog.CreateAsync(new("Window basic fixture", null, [], false, 59m), default);
            var reports = (await catalog.PublishAsync(pro.Id, pro.Revision, default)).CurrentVersion!.Id;
            var basic = (await catalog.PublishAsync(baseOnly.Id, baseOnly.Revision, default)).CurrentVersion!.Id;
            var previous = await db.RestaurantContracts.SingleAsync(row => row.RestaurantId == 1001);
            previous.StatusId = StatusIds.Contract(ContractStatus.Terminated);
            previous.PackageVersionId = reports;
            previous.StartDate = first.Date;
            previous.PackageActivatedAt = first;
            previous.EndDate = end.AddMonths(1);
            previous.SupersededAt = gap;
            await db.SaveChangesAsync();
            db.RestaurantContracts.AddRange(
                new RestaurantContract { ContractNumber = "window-gap", RestaurantId = 1001, PackageVersionId = basic,
                    StartDate = gap.Date, PackageActivatedAt = gap, SupersededAt = resume, EndDate = end.AddMonths(1),
                    StatusId = StatusIds.Contract(ContractStatus.Terminated) },
                new RestaurantContract { ContractNumber = "window-never-activated", RestaurantId = 1001, PackageVersionId = reports,
                    StartDate = gap, EndDate = resume, StatusId = StatusIds.Contract(ContractStatus.Terminated) },
                new RestaurantContract { ContractNumber = "window-after", RestaurantId = 1001, PackageVersionId = reports,
                    StartDate = resume.Date, PackageActivatedAt = resume, EndDate = end.AddMonths(1),
                    StatusId = StatusIds.Contract(ContractStatus.Active) });
            (await db.Restaurants.SingleAsync(row => row.Id == 1001)).TimeZone = "Asia/Baku";
            if (!await db.RolePermissions.AnyAsync(x => x.RoleId == (int)RoleCode.Owner && x.PermissionId == (int)PermissionCode.ViewReports))
                db.RolePermissions.Add(new() { RoleId = (int)RoleCode.Owner, PermissionId = (int)PermissionCode.ViewReports });
            var table = new Table { RestaurantId = 1001, TableNo = 17, Capacity = 4, IsActive = true };
            db.Tables.Add(table);
            await db.SaveChangesAsync();
            db.TableSessions.Add(new TableSession
            {
                RestaurantId = 1001, TableId = table.Id, WaiterUserId = 1007, OpenedAt = first,
                ClosedAt = gap.AddMinutes(5), StatusId = StatusIds.TableSession(TableSessionStatus.Closed)
            });
            var orders = new[] { first.AddTicks(-10), first, gap, resume.AddTicks(-10), resume, end }
                .Select(time => new Order { RestaurantId = 1001, TableId = table.Id, OpenedAt = time,
                    SourceId = (int)OrderSource.Waiter, StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Created) }).ToArray();
            db.Orders.AddRange(orders);
            await db.SaveChangesAsync();
            firstOrder = orders[1].Id;
            resumedOrder = orders[4].Id;
            var category = new Category { RestaurantId = 1001, Name = "Window fixture", Slug = "window-fixture", IsActive = true };
            var sold = new Item { RestaurantId = 1001, Category = category, Name = "Authorized product", BasePrice = 10,
                IsActive = true, IsAvailable = true, StatusId = StatusIds.Item(ItemStatus.Available) };
            var hidden = new Item { RestaurantId = 1001, Category = category, Name = "Gap product", BasePrice = 10,
                IsActive = true, IsAvailable = true, StatusId = StatusIds.Item(ItemStatus.Available) };
            db.Items.AddRange(sold, hidden);
            foreach (var (order, item) in new[] { (orders[1], sold), (orders[2], hidden) })
            {
                order.ServedAt = order.OpenedAt;
                order.StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served);
                db.OrderItems.Add(new() { Order = order, Item = item, NameSnapshot = item.Name, Quantity = 1,
                    UnitPrice = 10, UnitPriceSnapshot = 10, LineTotal = 10 });
            }
            db.Payments.AddRange(
                new Payment { RestaurantId = 1001, OrderId = orders[1].Id, Amount = 10, PaidAt = first,
                    PaymentMethodId = 4003, PaymentStatusId = StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Paid),
                    ProviderName = "fixture", ProviderRef = "window-first", CreatedByUserId = 1003 },
                new Payment { RestaurantId = 1001, OrderId = orders[2].Id, Amount = 20, PaidAt = gap,
                    PaymentMethodId = 4003, PaymentStatusId = StatusIds.Build(StatusType.PaymentStatus, (int)PaymentStatus.Paid),
                    ProviderName = "fixture", ProviderRef = "window-gap", CreatedByUserId = 1004 });
            await db.SaveChangesAsync();
            gapProduct = hidden.Id;
        }
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        var clock = new ContractBoundaryClock(end.AddDays(3));
        await using var app = await PackageReportWindowHostAsync(fixture, images, clock);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        FeedbackHttpActor(client, 1006);
        client.DefaultRequestHeaders.Add("X-Active-Role-Id", ((int)RoleCode.Owner).ToString(CultureInfo.InvariantCulture));
        client.DefaultRequestHeaders.Add("X-Active-Restaurant-Id", "1001");
        const string route = "/api/v1/dashboard/owner/reports";
        const string filter = "?restaurantId=1001&period=custom&from=2026-12-31&to=2027-01-01&kind=orders";
        using var blocked = await client.GetAsync(route + filter);
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
        var problem = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PackageReportPeriodsSeparated", problem.GetProperty("code").GetString());
        var options = problem.GetProperty("reportAccess").Deserialize<DashboardReportAccessOptions>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("Asia/Baku", options.TimeZone);
        Assert.Equal(0, options.DayStartHour);
        Assert.Equal(new[] { new DashboardReportWindow(first, gap), new DashboardReportWindow(resume, end) }, options.Windows);
        using var blockedExport = await client.GetAsync(route + "/export" + filter);
        Assert.Equal(HttpStatusCode.BadRequest, blockedExport.StatusCode);
        Assert.Equal(problem.GetProperty("reportAccess").GetRawText(),
            (await blockedExport.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reportAccess").GetRawText());
        var oldCsv = await client.GetStringAsync(route + "/export" + filter.Replace("to=2027-01-01", "to=2026-12-31", StringComparison.Ordinal));
        Assert.DoesNotContain("period_start_utc", oldCsv);
        Assert.Equal(2, oldCsv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        foreach (var (window, orderId) in options.Windows.Zip(new[] { firstOrder, resumedOrder }))
        {
            var request = filter + ReportWindowQuery(window.StartUtc, window.EndUtc);
            var report = (await client.GetFromJsonAsync<DashboardReportResponse>(route + request))!;
            Assert.Equal(window, report.EffectiveWindow);
            Assert.Equal(orderId, Assert.Single(report.Orders).Id);
            var csv = await client.GetStringAsync(route + "/export" + request);
            var lines = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Contains("\"period_start_utc\",\"period_end_utc_exclusive\"", lines[0]);
            Assert.Contains($"\"{window.StartUtc:O}\",\"{window.EndUtc:O}\",\"{orderId}\"", lines[1]);
        }
        var firstQuery = filter + ReportWindowQuery(first, gap);
        var payments = (await client.GetFromJsonAsync<DashboardReportResponse>(
            route + firstQuery.Replace("kind=orders", "kind=payments", StringComparison.Ordinal)))!;
        Assert.Equal(10m, Assert.Single(payments.Payments).Amount);
        Assert.Equal(1003, Assert.Single(payments.FilterOptions!.PaymentRecorders).Id);
        var products = (await client.GetFromJsonAsync<DashboardReportResponse>(
            route + firstQuery.Replace("kind=orders", "kind=product-sales&productView=never-sold", StringComparison.Ordinal)))!;
        Assert.Equal(gapProduct.ToString(CultureInfo.InvariantCulture), Assert.Single(products.Detail!.Rows).Id);
        var tables = (await client.GetFromJsonAsync<DashboardReportResponse>(
            route + firstQuery.Replace("kind=orders", "kind=tables", StringComparison.Ordinal)))!.Detail!;
        var cells = tables.Columns.Zip(Assert.Single(tables.Rows).Cells)
            .ToDictionary(pair => pair.First.Key, pair => pair.Second);
        Assert.Equal(1m, cells["visits"].Number);
        Assert.Equal(0m, cells["closedVisits"].Number);
        Assert.True(cells["occupiedMinutes"].Number is > 0 and < 20);
        Assert.Null(cells["averageSessionMinutes"].Number);
        Assert.Null(cells["liveSessionId"].Number);
        using var forged = await client.GetAsync(route + filter + ReportWindowQuery(first, gap.AddSeconds(1)));
        Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        using var noRights = await client.GetAsync(route + "/export" + filter + ReportWindowQuery(gap, resume));
        Assert.Equal(HttpStatusCode.Forbidden, noRights.StatusCode);
        using var oneSide = await client.GetAsync(route + filter + "&windowStartUtc=2026-12-31T15:32:19Z");
        Assert.Equal(HttpStatusCode.BadRequest, oneSide.StatusCode);
        using var foreign = await client.GetAsync(route + filter.Replace("1001", "2002", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.False((await foreign.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("reportAccess", out _));
    }

    [StockPostgresFact]
    public async Task PackageReportMonthlyQuarterlyAndYearlyPresetsShareExactScreenAndCsvCoverage()
    {
        await using var fixture = await FeedbackFixtureAsync();
        var yearStart = new DateTime(2027, 1, 1, 4, 0, 0, DateTimeKind.Utc);
        var gap = new DateTime(2027, 2, 10, 8, 10, 15, DateTimeKind.Utc).AddTicks(1_234_560);
        var resume = gap.AddHours(3).AddMinutes(20);
        var yearEnd = yearStart.AddYears(1);
        var clock = new ContractBoundaryClock(new DateTime(2027, 2, 12, 10, 0, 0, DateTimeKind.Utc));
        int[] orderIds;
        int reportsVersion, basicVersion, initialTermId;
        await using (var db = fixture.Context())
        {
            var catalog = PackageCatalogFor(db);
            var pro = await catalog.CreateAsync(new("Preset reports fixture", null, ["reports"], false, 169m), default);
            var basic = await catalog.CreateAsync(new("Preset basic fixture", null, [], false, 59m), default);
            reportsVersion = (await catalog.PublishAsync(pro.Id, pro.Revision, default)).CurrentVersion!.Id;
            basicVersion = (await catalog.PublishAsync(basic.Id, basic.Revision, default)).CurrentVersion!.Id;
            var initial = await db.RestaurantContracts.SingleAsync(x => x.RestaurantId == 1001);
            initialTermId = initial.Id;
            initial.StatusId = StatusIds.Contract(ContractStatus.Terminated);
            initial.PackageVersionId = reportsVersion;
            initial.PackageActivatedAt = yearStart;
            initial.StartDate = yearStart;
            initial.SupersededAt = gap;
            initial.EndDate = yearEnd;
            await db.SaveChangesAsync();
            db.RestaurantContracts.AddRange(
                new RestaurantContract { ContractNumber = "preset-gap", RestaurantId = 1001, PackageVersionId = basicVersion,
                    StartDate = gap, PackageActivatedAt = gap, SupersededAt = resume, EndDate = yearEnd,
                    StatusId = StatusIds.Contract(ContractStatus.Terminated) },
                new RestaurantContract { ContractNumber = "preset-after", RestaurantId = 1001, PackageVersionId = reportsVersion,
                    StartDate = resume, PackageActivatedAt = resume, EndDate = yearEnd,
                    StatusId = StatusIds.Contract(ContractStatus.Active) });
            var restaurant = await db.Restaurants.SingleAsync(x => x.Id == 1001);
            restaurant.TimeZone = "Asia/Baku";
            restaurant.ReportDayStartHour = 8;
            if (!await db.RolePermissions.AnyAsync(x => x.RoleId == (int)RoleCode.Owner && x.PermissionId == (int)PermissionCode.ViewReports))
                db.RolePermissions.Add(new() { RoleId = (int)RoleCode.Owner, PermissionId = (int)PermissionCode.ViewReports });
            var table = new Table { RestaurantId = 1001, TableNo = 17, Capacity = 4, IsActive = true };
            var category = new Category { RestaurantId = 1001, Name = "Preset fixture", Slug = "preset-fixture", IsActive = true };
            var item = new Item { RestaurantId = 1001, Category = category, Name = "Preset product", BasePrice = 10,
                IsActive = true, IsAvailable = true, StatusId = StatusIds.Item(ItemStatus.Available) };
            var orders = new[] { gap.AddTicks(-10), gap, resume }.Select(time => new Order
            {
                RestaurantId = 1001, Table = table, OpenedAt = time, ServedAt = time, SourceId = (int)OrderSource.Waiter,
                StatusId = StatusIds.Build(StatusType.Order, (int)OrderStatus.Served)
            }).ToArray();
            db.OrderItems.AddRange(orders.Select(order => new OrderItem { Order = order, Item = item, NameSnapshot = item.Name,
                Quantity = 1, UnitPrice = 10, UnitPriceSnapshot = 10, LineTotal = 10 }));
            await db.SaveChangesAsync();
            orderIds = orders.Select(order => order.Id).ToArray();
        }
        using var images = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var app = await PackageReportWindowHostAsync(fixture, images, clock);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        FeedbackHttpActor(client, 1006);
        client.DefaultRequestHeaders.Add("X-Active-Role-Id", ((int)RoleCode.Owner).ToString(CultureInfo.InvariantCulture));
        client.DefaultRequestHeaders.Add("X-Active-Restaurant-Id", "1001");
        var periods = new[]
        {
            (Preset: "month", Start: yearStart.AddDays(13), End: yearStart.AddDays(43)),
            (Preset: "quarter", Start: yearStart, End: yearStart.AddMonths(3)),
            (Preset: "year", Start: yearStart, End: yearEnd)
        };
        const string filter = "?restaurantId=1001&kind=orders&period=";
        const string route = "/api/v1/dashboard/owner/reports";
        foreach (var (preset, start, end) in periods)
        {
            using var blocked = await client.GetAsync(route + filter + preset);
            Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
            var problem = await blocked.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("PackageReportPeriodsSeparated", problem.GetProperty("code").GetString());
            var accessJson = problem.GetProperty("reportAccess");
            var access = accessJson.Deserialize<DashboardReportAccessOptions>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(DateOnly.FromDateTime(start), access.From);
            Assert.Equal(DateOnly.FromDateTime(end.AddDays(-1)), access.To);
            Assert.Equal("Asia/Baku", access.TimeZone);
            Assert.Equal(8, access.DayStartHour);
            Assert.Equal(new[] { new DashboardReportWindow(start, gap), new DashboardReportWindow(resume, end) }, access.Windows);
            using var blockedCsv = await client.GetAsync(route + "/export" + filter + preset);
            Assert.Equal(HttpStatusCode.BadRequest, blockedCsv.StatusCode);
            Assert.Equal(accessJson.GetRawText(),
                (await blockedCsv.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reportAccess").GetRawText());
            var pinned = filter + (preset == "month" ? "custom" : preset) +
                $"&from={access.From:yyyy-MM-dd}&to={access.To:yyyy-MM-dd}&dayStartHour={access.DayStartHour}";
            await AssertPresetWindowAsync(client, pinned, access.Windows[0], orderIds[0]);
            await AssertPresetWindowAsync(client, pinned, access.Windows[1], orderIds[2]);
        }

        foreach (var (preset, start, end) in periods.Where(value => value.Preset is "quarter" or "year"))
        {
            var query = filter + preset + $"&from={start:yyyy-MM-dd}&to={end.AddDays(-1):yyyy-MM-dd}&dayStartHour=8";
            var heldStart = yearStart.AddMonths(1);
            var heldEnd = yearStart.AddMonths(2);
            foreach (var endpoint in new[] { route, route + "/export" })
            {
                using var blocked = await client.GetAsync(endpoint + query + ReportWindowQuery(heldStart, heldEnd));
                Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);
                var problem = await blocked.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal("PackageReportPeriodsSeparated", problem.GetProperty("code").GetString());
                var recovery = problem.GetProperty("reportAccess")
                    .Deserialize<DashboardReportAccessOptions>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                Assert.Equal(DateOnly.FromDateTime(start), recovery.From);
                Assert.Equal(DateOnly.FromDateTime(end.AddDays(-1)), recovery.To);
                Assert.Equal("Asia/Baku", recovery.TimeZone);
                Assert.Equal(8, recovery.DayStartHour);
                Assert.Equal(new[] { new DashboardReportWindow(heldStart, gap), new DashboardReportWindow(resume, heldEnd) }, recovery.Windows);
                var retry = filter + preset + $"&from={recovery.From:yyyy-MM-dd}&to={recovery.To:yyyy-MM-dd}&dayStartHour={recovery.DayStartHour}";
                await AssertPresetWindowAsync(client, retry, recovery.Windows[0], orderIds[0]);
                await AssertPresetWindowAsync(client, retry, recovery.Windows[1], orderIds[2]);
            }
        }

        const string productsYear = "?restaurantId=1001&period=year&kind=product-sales";
        var yearReport = (await client.GetFromJsonAsync<DashboardReportResponse>(
            route + productsYear + ReportWindowQuery(yearStart, gap)))!;
        Assert.Equal(12, yearReport.Months!.Count);
        Assert.Equal(new DashboardReportMonth(1, 0, 0, false) { Coverage = "full" }, yearReport.Months[0]);
        Assert.Equal(new DashboardReportMonth(2, 1, 10, false) { Coverage = "partial" }, yearReport.Months[1]);
        Assert.All(yearReport.Months.Skip(2), month =>
        {
            Assert.Equal("outside-window", month.Coverage);
            Assert.Null(month.Quantity);
            Assert.Null(month.Amount);
            Assert.False(month.Incomplete);
        });

        await using (var db = fixture.Context())
        {
            (await db.RestaurantContracts.SingleAsync(x => x.Id == initialTermId)).PackageVersionId = basicVersion;
            await db.SaveChangesAsync();
        }
        foreach (var (preset, _, end) in periods)
        {
            var clipped = (await client.GetFromJsonAsync<DashboardReportResponse>(route + filter + preset))!;
            Assert.Equal(new DashboardReportWindow(resume, end), clipped.EffectiveWindow);
            Assert.Equal(orderIds[2], Assert.Single(clipped.Orders).Id);
            await AssertPresetWindowAsync(client, filter + preset, new(resume, end), orderIds[2]);
        }

        await using (var db = fixture.Context())
        {
            (await db.RestaurantContracts.SingleAsync(x => x.Id == initialTermId)).PackageVersionId = reportsVersion;
            (await db.RestaurantContracts.SingleAsync(x => x.ContractNumber == "preset-gap")).PackageVersionId = reportsVersion;
            await db.SaveChangesAsync();
        }
        foreach (var (preset, start, end) in periods)
        {
            var full = (await client.GetFromJsonAsync<DashboardReportResponse>(route + filter + preset))!;
            Assert.Equal(new DashboardReportWindow(start, end), full.EffectiveWindow);
            Assert.Equal(orderIds.Order(), full.Orders.Select(row => row.Id).Order());
            await AssertPresetWindowAsync(client, filter + preset, new(start, end), orderIds);
        }
        var fullYear = (await client.GetFromJsonAsync<DashboardReportResponse>(route + productsYear))!;
        Assert.All(fullYear.Months!, month => Assert.Equal("full", month.Coverage));
        Assert.Equal(3, fullYear.Months![1].Quantity);
    }

    /// <summary>Sintetik PostgreSQL bazasını real hesabat və ixrac HTTP girişlərinə bağlayır.</summary>
    private static Task<Microsoft.AspNetCore.Builder.WebApplication> PackageReportWindowHostAsync(Database fixture,
        ImageProcessingManager images, TimeProvider clock)
        => PanoramaHostAsync(fixture, images, configure: services =>
        {
            services.AddScoped<IDashboardReportService>(provider =>
            {
                var db = provider.GetRequiredService<ECafeDbContext>();
                var repository = new DashboardRepository(db, clock);
                return new DashboardReportManager(provider.GetRequiredService<IHttpContextAccessor>(), Mock.Of<IMapper>(),
                    new ConfigurationBuilder().Build(), repository, repository, clock,
                    new PackageReportPeriodAccess(new RestaurantContractRepository(db)));
            });
            services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<GetDashboardReportQuery>());
        });

    /// <summary>Ekran və CSV üçün eyni mikrosaniyə sərhədlərini və eyni sifarişləri yoxlayır.</summary>
    private static async Task AssertPresetWindowAsync(HttpClient client, string filter, DashboardReportWindow window, params int[] orderIds)
    {
        const string route = "/api/v1/dashboard/owner/reports";
        var query = filter + ReportWindowQuery(window.StartUtc, window.EndUtc);
        var report = (await client.GetFromJsonAsync<DashboardReportResponse>(route + query))!;
        Assert.Equal(window, report.EffectiveWindow);
        Assert.Equal(orderIds.Order(), report.Orders.Select(row => row.Id).Order());
        var csv = await client.GetStringAsync(route + "/export" + query);
        var lines = csv.TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(orderIds.Length + 1, lines.Length);
        Assert.Contains("\"period_start_utc\",\"period_end_utc_exclusive\"", lines[0]);
        foreach (var orderId in orderIds)
            Assert.Contains(lines.Skip(1), line => line.Contains($"\"{window.StartUtc:O}\",\"{window.EndUtc:O}\",\"{orderId}\",", StringComparison.Ordinal));
    }

    /// <summary>Serverin mikrosaniyə dəqiqliyində verdiyi UTC sərhədlərini sorğuda itirmədən saxlayır.</summary>
    private static string ReportWindowQuery(DateTime start, DateTime end)
        => $"&windowStartUtc={Uri.EscapeDataString(start.ToString("O", CultureInfo.InvariantCulture))}" +
            $"&windowEndUtc={Uri.EscapeDataString(end.ToString("O", CultureInfo.InvariantCulture))}";
}
