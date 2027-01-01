using AutoMapper;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECafe.Api.Filters;
using ECafe.Application.DTOs.Packages;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Application.Features.Commands.RestaurantContract;
using ECafe.Application.Repositories.Dashboard;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Application.Services.RestaurantContract;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Application.Services.RestaurantContract.Concrete;
using ECafe.Application.Services.Workflow.Abstract;
using ECafe.Application.Validation;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Migrations;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.Restaurant;
using ECafe.Infrastructure.Repositories.RestaurantContract;
using ECafe.Infrastructure.Repositories.User;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using FluentValidation;
using MediatR;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public async Task RestaurantPackageMigrationIsAdditiveAndKeepsLegacyContractUnassigned()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var migration = new AddRestaurantPackageCatalog { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var pricing = new AddVersionedPackagePricing { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        var generator = db.GetService<IMigrationsSqlGenerator>();
        foreach (var command in generator.Generate(pricing.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.DownOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        foreach (var command in generator.Generate(pricing.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText);
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.All(await db.RestaurantContracts.AsNoTracking().ToArrayAsync(), contract =>
        {
            Assert.Null(contract.PackageVersionId);
            Assert.False(contract.FloorPlanIncluded);
            Assert.Null(contract.PackageFee);
            Assert.Null(contract.PanoramaCaptureFee);
        });
        await PackageCatalogFor(db).CreateAsync(new("Rollback guard", null, [], false, 59m), default);
        var pricingDown = generator.Generate(pricing.DownOperations, db.Model).First();
        var pricingError = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(pricingDown.CommandText));
        Assert.Equal("P0001", pricingError.SqlState);
        var down = generator.Generate(migration.DownOperations, db.Model).First();
        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(down.CommandText));
        Assert.Equal("P0001", error.SqlState);
        Assert.Single(await db.Set<RestaurantPackage>().ToArrayAsync());
    }

    [StockPostgresFact]
    public async Task RestaurantPackageHttpCatalogEnforcesAdminAccessAndPublicProjection()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using (var db = fixture.Context())
        {
            if (!await db.RolePermissions.AnyAsync(value => value.RoleId == (int)RoleCode.Owner &&
                value.PermissionId == (int)PermissionCode.ManageRestaurantContracts))
                db.RolePermissions.Add(new RolePermission { RoleId = (int)RoleCode.Owner,
                    PermissionId = (int)PermissionCode.ManageRestaurantContracts });
            await db.SaveChangesAsync();
        }
        using var processor = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var app = await PanoramaHostAsync(fixture, processor, configure: services =>
        {
            services.AddScoped(provider => PackageCatalogFor(provider.GetRequiredService<ECafeDbContext>()));
            services.AddScoped<IRestaurantContractService>(provider => PackageContractsFor(provider.GetRequiredService<ECafeDbContext>(),
                accessor: provider.GetRequiredService<IHttpContextAccessor>()));
            services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<CreateRestaurantContractCommand>());
            services.AddScoped<IValidator<CreateRestaurantContractCommand>, CreateRestaurantContractCommandValidator>();
            services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
            services.AddSingleton(Mock.Of<ITextLocalizer>());
            services.Configure<MvcOptions>(options => options.Filters.Add<LocalizedResponseFilter>());
        });
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        const string admin = "/api/v1/admin/packages";
        const string website = "/api/v1/public/packages";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(admin)).StatusCode);
        FeedbackHttpActor(client, 1006, 1001);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(admin)).StatusCode);
        FeedbackHttpActor(client, 1005);
        var created = await client.PostAsJsonAsync(admin, new CreatePackageRequest("Synthetic", "private note", ["orders"], false, 59m));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<AdminPackageResponse>())!;
        Assert.Empty((await client.GetFromJsonAsync<PublicPackageResponse[]>(website))!);
        Assert.Equal(draft.Id, Assert.Single((await client.GetFromJsonAsync<AdminPackageResponse[]>(admin))!).Id);
        var published = await client.PostAsJsonAsync($"{admin}/{draft.Id}/publish", new ChangePackageStateRequest(draft.Revision));
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        var released = (await published.Content.ReadFromJsonAsync<AdminPackageResponse>())!;
        const string quoteUrl = "/api/v1/admin/restaurants/1001/contracts/quote";
        var start = PackageTestToday();
        var query = new ContractPricingRequest(released.CurrentVersion!.Id, start, start.AddMonths(2), true, 30m);
        using var quote = await client.PostAsJsonAsync(quoteUrl, query);
        Assert.Equal(HttpStatusCode.OK, quote.StatusCode);
        Assert.Equal(new ContractPricingResponse(59m, 118m, 30m, 148m), await quote.Content.ReadFromJsonAsync<ContractPricingResponse>());
        const string createUrl = "/api/v1/admin/restaurants/1001/contracts";
        var request = new CreateRestaurantContractRequest
        {
            PackageVersionId = query.PackageVersionId, StartDate = query.StartDate, EndDate = query.EndDate,
            PanoramaAgreed = true, PanoramaCaptureFee = 30m, ExpectedTotal = 147m
        };
        using var rejected = await client.PostAsJsonAsync(createUrl, request);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        request.ExpectedTotal = 148m;
        using var saved = await client.PostAsJsonAsync(createUrl, request);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var id = await saved.Content.ReadFromJsonAsync<int>();
        await using (var verify = fixture.Context())
        {
            var contract = await verify.RestaurantContracts.AsNoTracking().SingleAsync(value => value.Id == id);
            Assert.Equal(148m, contract.Amount);
            Assert.Equal(118m, contract.PackageFee);
            Assert.Equal(30m, contract.PanoramaCaptureFee);
        }
        FeedbackHttpActor(client, 1006, 1001);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(quoteUrl, query)).StatusCode);
        client.DefaultRequestHeaders.Clear();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(quoteUrl, query)).StatusCode);
        var visible = await client.GetStringAsync(website);
        using var json = JsonDocument.Parse(visible);
        var row = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal("Synthetic", row.GetProperty("name").GetString());
        Assert.Equal(59m, row.GetProperty("currentVersion").GetProperty("monthlyPrice").GetDecimal());
        Assert.False(row.TryGetProperty("internalDescription", out _));
        Assert.False(row.TryGetProperty("draftModules", out _));
        Assert.DoesNotContain("private note", visible, StringComparison.Ordinal);
    }

    [StockPostgresFact]
    public async Task RestaurantPackagePricingUsesStoredVersionAndOnlyExplicitNewCaptureFee()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Priced package", null, ["orders"], false), default);
        Assert.Equal(ErrorCode.PackageMonthlyPriceRequired, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => catalog.PublishAsync(draft.Id, draft.Revision, default))).Code);
        var priced = await catalog.UpdateDraftAsync(draft.Id, new(draft.Revision, ["orders"], 59m), default);
        var published = await catalog.PublishAsync(draft.Id, priced.Revision, default);
        var manager = PackageContractsFor(db);
        var start = PackageTestToday();
        var end = start.AddMonths(2);
        var version = published.CurrentVersion!.Id;
        var quote = await manager.QuoteAsync(1001, new(version, start, end, true, 30m), default);
        Assert.Equal(new ContractPricingResponse(59m, 118m, 30m, 148m), quote);
        var request = new CreateRestaurantContractRequest
        {
            PackageVersionId = version, StartDate = start, EndDate = end,
            PanoramaAgreed = true, PanoramaCaptureFee = 30m, ExpectedTotal = 147m, Amount = 1m
        };
        Assert.Equal(ErrorCode.ContractPricingChanged, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => manager.CreateAsync(1001, request))).Code);
        Assert.False(await db.RestaurantContracts.AnyAsync(row => row.PackageVersionId == version));
        request.ExpectedTotal = quote.Total;
        var id = await manager.CreateAsync(1001, request);
        var changed = await catalog.UpdateDraftAsync(draft.Id, new(published.Revision, ["orders"], 79m), default);
        var replacement = await catalog.PublishAsync(draft.Id, changed.Revision, default);
        Assert.Equal(158m, (await manager.QuoteAsync(1001, new(replacement.CurrentVersion!.Id, start, end, true), default)).Total);
        Assert.Equal(quote, (await manager.GetByRestaurantAsync(1001)).Single(row => row.Id == id).Pricing);
        Assert.Equal(quote, await manager.QuoteAsync(1001, new(0, start, end, false, ContractId: id), default));
        Assert.Equal(ErrorCode.ContractNotFound, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => manager.QuoteAsync(2002, new(0, start, end, false, ContractId: id), default))).Code);
    }

    [StockPostgresFact]
    public async Task LateContractEditCannotUndoPackageActivation()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int legacyId;
        int newId;
        int? initialFileId;
        await using (var setup = fixture.Context())
        {
            legacyId = (await setup.RestaurantContracts.SingleAsync(value => value.RestaurantId == 1001)).Id;
            var catalog = PackageCatalogFor(setup);
            var draft = await catalog.CreateAsync(new("Package activation race", null, ["orders"], false, 142m), default);
            var published = await catalog.PublishAsync(draft.Id, draft.Revision, default);
            newId = await PackageContractsFor(setup).CreateAsync(1001, PackageContractRequest(published.CurrentVersion!.Id));
            var replacement = await setup.RestaurantContracts.SingleAsync(value => value.Id == newId);
            initialFileId = replacement.FileId;
            replacement.StatusId = StatusIds.Contract(ContractStatus.PendingSignature);
            await setup.SaveChangesAsync();
        }

        var documents = new Mock<IContractFileService>();
        var unusedPdf = NewPackageTestPdf();
        documents.Setup(value => value.GenerateAndUploadAsync(It.IsAny<Restaurant>(), It.IsAny<string>(), It.IsAny<CreateRestaurantContractRequest>()))
            .Returns(async () =>
            {
                await using var other = fixture.Context();
                var replacement = await other.RestaurantContracts.SingleAsync(value => value.Id == newId);
                replacement.StatusId = StatusIds.Contract(ContractStatus.OwnerApproved);
                await other.SaveChangesAsync();
                await PackageContractsFor(other).ActivateAsync(1001, newId);
                return unusedPdf;
            });
        await using (var editing = fixture.Context())
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => PackageContractsFor(editing, documents)
                .UpdateAsync(1001, newId, new() { Amount = 284m, StartDate = PackageTestToday(), EndDate = PackageTestToday().AddMonths(2) }));
            Assert.Equal(ErrorCode.RestaurantContractChanged, error.Code);
        }
        documents.Verify(value => value.DiscardUnlinkedAsync(unusedPdf), Times.Once);
        await using var check = fixture.Context();
        var legacy = await check.RestaurantContracts.SingleAsync(value => value.Id == legacyId);
        var current = await PackageContractsFor(check).GetActiveAsync(1001);
        Assert.Equal(StatusIds.Contract(ContractStatus.Terminated), legacy.StatusId);
        Assert.NotNull(legacy.SupersededAt);
        Assert.Equal(newId, current.Id);
        Assert.NotNull(current.PackageActivatedAt);
        Assert.Equal(initialFileId, current.FileId);
        Assert.Equal(142m, current.Amount);
        Assert.False(await check.Files.AnyAsync(value => value.Token == unusedPdf.Token));
    }

    [StockPostgresFact]
    public async Task LateDraftEditWithSameStatusDoesNotOverwriteNewerDocument()
    {
        await using var fixture = await FeedbackFixtureAsync();
        int contractId;
        await using (var setup = fixture.Context())
        {
            var catalog = PackageCatalogFor(setup);
            var draft = await catalog.CreateAsync(new("Package draft race", null, ["orders"], false, 142m), default);
            var published = await catalog.PublishAsync(draft.Id, draft.Revision, default);
            contractId = await PackageContractsFor(setup).CreateAsync(1001, PackageContractRequest(published.CurrentVersion!.Id));
        }

        var files = new Mock<IContractFileService>();
        var unusedPdf = NewPackageTestPdf();
        files.Setup(value => value.GenerateAndUploadAsync(It.IsAny<Restaurant>(), It.IsAny<string>(), It.IsAny<CreateRestaurantContractRequest>()))
            .Returns(async () =>
            {
                await using var other = fixture.Context();
                await PackageContractsFor(other).UpdateAsync(1001, contractId, new()
                    { Amount = 284m, StartDate = PackageTestToday(), EndDate = PackageTestToday().AddMonths(2) });
                return unusedPdf;
            });
        await using (var editing = fixture.Context())
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(() => PackageContractsFor(editing, files).UpdateAsync(1001,
                contractId, new() { Amount = 426m, StartDate = PackageTestToday(), EndDate = PackageTestToday().AddMonths(3) }));
            Assert.Equal(ErrorCode.RestaurantContractChanged, error.Code);
        }
        files.Verify(value => value.DiscardUnlinkedAsync(unusedPdf), Times.Once);
        await using var check = fixture.Context();
        Assert.Equal(284m, (await check.RestaurantContracts.SingleAsync(value => value.Id == contractId)).Amount);
    }

    [StockPostgresFact]
    public async Task RestaurantPackageVersionAndArchiveLeaveContractSnapshotUntouched()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var manager = PackageContractsFor(db);
        var draft = await catalog.CreateAsync(new("Restaurant", "Private explanation", ["orders", "kitchen"], false, 142m), default);
        var upcoming = await catalog.CreateAsync(new("Management", "Private roadmap", [], true), default);
        Assert.Empty(await catalog.PublicListAsync(default));
        Assert.Equal(ErrorCode.PackageVersionUnavailable, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => catalog.PublishAsync(upcoming.Id, upcoming.Revision, default))).Code);
        var first = await catalog.PublishAsync(draft.Id, draft.Revision, default);
        var originalVersion = first.CurrentVersion!.Id;
        var pending = await manager.CreateAsync(1001, PackageContractRequest(originalVersion, true));
        Assert.Null((await manager.GetActiveAsync(1001)).Package);
        await PackageAccessFixture.For(db).RequireOrdersAsync(1001, default);

        var revised = await catalog.UpdateDraftAsync(draft.Id, new(first.Revision, []), default);
        var second = await catalog.PublishAsync(draft.Id, revised.Revision, default);
        var renamed = await catalog.UpdateMetadataAsync(draft.Id, new(second.Revision, "Public rename", "Never public"), default);
        Assert.Equal(ErrorCode.PackageVersionUnavailable, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => manager.CreateAsync(1001, PackageContractRequest(originalVersion)))).Code);
        Assert.Equal(second.CurrentVersion!.Id, Assert.Single(await catalog.PublicListAsync(default)).CurrentVersion.Id);
        Assert.Equal(2, (await catalog.AdminDetailAsync(draft.Id, default)).Versions!.Count);

        var ownerApproved = await db.RestaurantContracts.SingleAsync(value => value.Id == pending);
        ownerApproved.StatusId = StatusIds.Contract(ContractStatus.OwnerApproved);
        await db.SaveChangesAsync();
        await manager.ActivateAsync(1001, pending);
        var active = await manager.GetActiveAsync(1001);
        Assert.Equal(originalVersion, active.Package!.VersionId);
        Assert.Equal("Restaurant", active.Package.Name);
        Assert.Equal(new[] { "orders", "kitchen" }, active.Package.Modules);
        Assert.Equal(142m, active.Amount);
        Assert.True(active.FloorPlanIncluded);
        Assert.True(await db.Set<RestaurantFloorPlan>().AnyAsync(value => value.RestaurantId == 1001 && value.Enabled));
        Assert.NotNull((await manager.GetByRestaurantAsync(1001)).Single(value => value.Package is null).SupersededAt);

        var downgrade = await manager.CreateAsync(1001, PackageContractRequest(second.CurrentVersion.Id));
        await PackageAccessFixture.For(db).RequireOrdersAsync(1001, default);
        await catalog.ArchiveAsync(draft.Id, renamed.Revision, default);
        Assert.Empty(await catalog.PublicListAsync(default));
        Assert.Equal(originalVersion, (await manager.GetActiveAsync(1001)).Package!.VersionId);
        Assert.Equal(ErrorCode.PackageVersionUnavailable, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => manager.CreateAsync(1001, PackageContractRequest(second.CurrentVersion.Id)))).Code);
        var downgradeApproved = await db.RestaurantContracts.SingleAsync(value => value.Id == downgrade);
        downgradeApproved.StatusId = StatusIds.Contract(ContractStatus.OwnerApproved);
        await db.SaveChangesAsync();
        await manager.ActivateAsync(1001, downgrade);
        Assert.Equal(second.CurrentVersion.Id, (await manager.GetActiveAsync(1001)).Package!.VersionId);
        Assert.Equal(ErrorCode.PackageModuleUnavailable, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => PackageAccessFixture.For(db).RequireOrdersAsync(1001, default))).Code);
        Assert.False(await PackageAccessFixture.For(db).AllowsFloorPlanAsync(1001, default));
        Assert.True(await db.Set<RestaurantFloorPlan>().AnyAsync(value => value.RestaurantId == 1001 && value.Enabled));
    }

    [StockPostgresFact]
    public async Task RestaurantPackagePublicationDuringDocumentPreparationRejectsStaleContractAtomically()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Concurrent", null, ["orders"], false, 142m), default);
        var first = await catalog.PublishAsync(draft.Id, draft.Revision, default);
        var files = new Mock<IContractFileService>();
        var pdf = NewPackageTestPdf();
        files.Setup(value => value.GenerateAndUploadAsync(It.IsAny<Restaurant>(), It.IsAny<string>(), It.IsAny<CreateRestaurantContractRequest>()))
            .Returns(async () =>
            {
                await using var other = fixture.Context();
                var author = PackageCatalogFor(other);
                var edited = await author.UpdateDraftAsync(draft.Id, new(first.Revision, ["reports"]), default);
                await author.PublishAsync(draft.Id, edited.Revision, default);
                return pdf;
            });
        var manager = PackageContractsFor(db, files);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => manager.CreateAsync(1001, PackageContractRequest(first.CurrentVersion!.Id)));
        Assert.Equal(ErrorCode.PackageVersionUnavailable, error.Code);
        files.Verify(value => value.DiscardUnlinkedAsync(pdf), Times.Once);
        Assert.Empty(await db.RestaurantContracts.Where(value => value.PackageVersionId != null).ToListAsync());
        Assert.Null((await manager.GetActiveAsync(1001)).Package);
    }

    [StockPostgresFact]
    public async Task RestaurantPackageKeepsOwnerReportAndCsvPeriodWithinActualHistoricalAccess()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var db = fixture.Context();
        var catalog = PackageCatalogFor(db);
        var draft = await catalog.CreateAsync(new("Historical sales", null, ["reports"], false, 142m), default);
        var released = await catalog.PublishAsync(draft.Id, draft.Revision, default);
        var window = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
        var legacy = await db.RestaurantContracts.SingleAsync(value => value.RestaurantId == 1001);
        legacy.StartDate = window.AddDays(-5);
        legacy.StatusId = StatusIds.Contract(ContractStatus.Terminated);
        legacy.SupersededAt = window;
        db.RestaurantContracts.Add(new RestaurantContract
        {
            RestaurantId = 1001,
            ContractNumber = "packaged-history-fixture",
            StatusId = StatusIds.Contract(ContractStatus.Expired),
            PackageVersionId = released.CurrentVersion!.Id,
            PackageNameSnapshot = "Historical sales",
            StartDate = window,
            PackageActivatedAt = window,
            EndDate = window.AddDays(4)
        });
        await db.SaveChangesAsync();
        var period = new DashboardPeriod(new(2026, 12, 1), new(2026, 12, 31), "Asia/Baku", window.AddDays(-9),
            window.AddDays(22), window.AddDays(-40), window.AddDays(-9));
        var access = new PackageReportPeriodAccess(new RestaurantContractRepository(db));
        var actual = await access.ConstrainAsync(new(1006, RoleCode.Owner, 1001, false), period, 0, default);
        Assert.Equal(window.AddDays(-5), actual.StartUtc);
        Assert.Equal(window.AddDays(4), actual.EndUtc);
        Assert.Equal(period, await access.ConstrainAsync(new(1006, RoleCode.Owner, 2002, false), period, 0, default));
        Assert.Equal(ErrorCode.RestaurantContextRequired, (await Assert.ThrowsAsync<ECafe.Application.Common.Exceptions.BadRequestException>(
            () => access.ConstrainAsync(new(1006, RoleCode.Owner, null, false), period, 0, default))).Code);
    }

    [StockPostgresFact]
    public async Task RestaurantPackagePublishAndDraftFromSameRevisionHaveOneWinner()
    {
        await using var fixture = await FeedbackFixtureAsync();
        await using var initial = fixture.Context();
        var draft = await PackageCatalogFor(initial).CreateAsync(new("Race", null, ["orders"], false, 142m), default);
        async Task<ErrorCode?> AttemptAsync(bool publish)
        {
            await using var db = fixture.Context();
            var catalog = PackageCatalogFor(db);
            try
            {
                if (publish)
                    await catalog.PublishAsync(draft.Id, draft.Revision, default);
                else
                    await catalog.UpdateDraftAsync(draft.Id, new(draft.Revision, ["reports"]), default);
                return null;
            }
            catch (BusinessRuleException error) { return error.Code; }
        }
        var results = await Task.WhenAll(AttemptAsync(true), AttemptAsync(false));
        Assert.Single(results, result => result is null);
        Assert.Equal(ErrorCode.PackageChanged, Assert.Single(results, result => result.HasValue));
        await using var read = fixture.Context();
        var actual = await PackageCatalogFor(read).AdminDetailAsync(draft.Id, default);
        if (actual.CurrentVersion is { } published)
            Assert.Equal(new[] { "orders" }, published.Modules);
        else
            Assert.Equal(new[] { "reports" }, actual.DraftModules);
    }

    /// <summary>İzolyasiya bazasında normal paket repository-si və tranzaksiyanı işlədir.</summary>
    private static RestaurantPackageCatalog PackageCatalogFor(ECafeDbContext db)
        => new(new RestaurantPackageRepository(db), new BaseRepository<RestaurantPackageVersion>(db), new Transactions(db), TimeProvider.System);

    /// <summary>Həqiqi müqavilə persistence-i ilə xarici PDF və bildiriş sərhədlərini lokal əvəzləyir.</summary>
    private static RestaurantContractManager PackageContractsFor(ECafeDbContext db, Mock<IContractFileService>? customFiles = null,
        IHttpContextAccessor? accessor = null, IWorkflowActionService? workflowService = null, TimeProvider? clock = null)
    {
        var files = customFiles ?? new Mock<IContractFileService>();
        if (customFiles is null)
            files.Setup(value => value.GenerateAndUploadAsync(It.IsAny<Restaurant>(), It.IsAny<string>(), It.IsAny<CreateRestaurantContractRequest>()))
                .ReturnsAsync(NewPackageTestPdf);
        var workflow = new Mock<IWorkflowActionService>();
        workflow.Setup(value => value.GetAvailableActionsAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int?>(), It.IsAny<int?>()))
            .ReturnsAsync([]);
        return new(accessor ?? PanoramaHttp(), Mock.Of<IMapper>(), new ConfigurationBuilder().Build(), new RestaurantContractRepository(db, clock),
            new RestaurantRepository(db), files.Object, Mock.Of<IAuditLogService>(), new UserRestaurantRepository(db),
            new UserRepository(db), Mock.Of<INotificationService>(), workflowService ?? workflow.Object, Mock.Of<IFileAccessUrlService>(),
            Mock.Of<IUserRealtimeNotifier>(), PackageCatalogFor(db), new RestaurantPackageRepository(db), new Transactions(db),
            new BaseRepository<RestaurantFloorPlan>(db), clock);
    }

    /// <summary>Canlı fayl provayderi olmadan müqavilə qeydinin bağlayacağı sintetik faylı qurur.</summary>
    private static Domain.Entities.File NewPackageTestPdf()
        => new() { Name = "synthetic-contract", Token = Guid.NewGuid().ToString("N"), Extension = ".pdf", Size = 1,
            Url = string.Empty, FileTypeId = 9, CreatedBy = "1005" };

    /// <summary>Sınaqda qüvvəyə minə bilən sintetik müqavilə şərtləri hazırlayır.</summary>
    private static CreateRestaurantContractRequest PackageContractRequest(int version, bool floorPlan = false)
        => new() { PackageVersionId = version, FloorPlanIncluded = floorPlan, Amount = 142m,
            StartDate = PackageTestToday(), EndDate = PackageTestToday().AddMonths(1) };

    /// <summary>Paket sınağının tarixini UTC günü yox, yekun istifadəçinin Bakı təqvimi ilə qurur.</summary>
    private static DateTime PackageTestToday() => ContractCalendar.DateToken(DateTime.UtcNow);
}
