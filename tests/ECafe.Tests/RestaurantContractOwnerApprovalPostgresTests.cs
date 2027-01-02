using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using AutoMapper;
using ECafe.Application.DTOs.File;
using ECafe.Application.Features.Queries.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.FileAccess.Concrete;
using ECafe.Application.Services.ImageProcessing.Concrete;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Application.Services.RestaurantContract.Concrete;
using ECafe.Application.Services.Workflow.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Domain.Workflow;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories;
using ECafe.Infrastructure.Repositories.File;
using ECafe.Infrastructure.Repositories.Reservation;
using ECafe.Infrastructure.Repositories.ReservationRefund;
using ECafe.Infrastructure.Repositories.UserRestaurant;
using ECafe.Shared.Http;
using ECafe.Shared.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using PdfSharp.Pdf.IO;
using Xunit;
using StoredFile = ECafe.Domain.Entities.File;

namespace ECafe.Tests;

public sealed partial class MobileAuthPostgresTests
{
    [StockPostgresFact]
    public Task ContractOwnerApprovalHttpStampsOnlyTheApprovedPrivateDocument()
        => AssertOwnerApprovalDocumentReadAsync(legacyLogo: false);

    [StockPostgresFact]
    public Task ContractOfficialReadHttpUpdatesLegacyLogoAndPreservesApproval()
        => AssertOwnerApprovalDocumentReadAsync(legacyLogo: true);

    /// <summary>Sahibkar və adminin rəsmi PDF yolunu həm cari, həm də köhnə loqolu sintetik sənədlə yoxlayır.</summary>
    private static async Task AssertOwnerApprovalDocumentReadAsync(bool legacyLogo)
    {
        await using var fixture = await FeedbackFixtureAsync();
        var generator = new ContractDocumentGenerator();
        var terms = ContractDocumentGeneratorTests.V3Contract(false);
        var original = legacyLogo ? ContractPdfOfficialReadTests.ReadFixture(ContractPdfOfficialReadTests.LegacySingle)
            : generator.Generate(terms).Bytes;
        var originalSnapshot = original.ToArray();
        var adminOriginal = generator.Generate(ContractDocumentGeneratorTests.V3Contract(true)).Bytes;
        var approvedCandidate = ContractPdfFile(original, "owner-approval-pdf");
        var adminOnly = ContractPdfFile(adminOriginal, "admin-activation-pdf");
        var pending = new RestaurantContract
        {
            RestaurantId = 1001, ContractNumber = terms.ContractNumber, Amount = terms.Amount,
            StartDate = PackageTestToday(), EndDate = PackageTestToday().AddMonths(12),
            StatusId = StatusIds.Contract(ContractStatus.PendingSignature), PaymentPolicyId = terms.PaymentPolicyId,
            File = approvedCandidate
        };

        await using (var db = fixture.Context())
        {
            await ConfigureOwnerApprovalFixtureAsync(db, pending);
            var active = await db.RestaurantContracts.SingleAsync(row => row.RestaurantId == 2002);
            active.ContractNumber = ContractDocumentGeneratorTests.V3Contract(true).ContractNumber;
            active.File = adminOnly;
            active.SignedAt = DateTime.UtcNow.AddHours(-1);
            active.SignedByUserId = 1005;
            await db.SaveChangesAsync();
        }

        var storage = new Mock<IMinioService>(MockBehavior.Strict);
        var storedResponse = new GetFileResponse(original, "application/pdf");
        storage.Setup(value => value.GetFileAsync(approvedCandidate.Token)).ReturnsAsync(storedResponse);
        storage.Setup(value => value.GetFileAsync(adminOnly.Token)).ReturnsAsync(() => new GetFileResponse(adminOriginal, "application/pdf"));
        using var processor = new ImageProcessingManager(new ConfigurationBuilder().Build());
        await using var app = await PanoramaHostAsync(fixture, processor, configure: services =>
        {
            var claims = new Mock<IClaimsTransformation>();
            claims.Setup(transform => transform.TransformAsync(It.IsAny<ClaimsPrincipal>())).Returns((ClaimsPrincipal principal) =>
            {
                if (principal.Identity is ClaimsIdentity identity &&
                    identity.HasClaim(AuthenticationClaimTypes.UserId, "1006") &&
                    !identity.HasClaim(claim => claim.Type == AuthenticationClaimTypes.RestaurantIds))
                {
                    identity.AddClaim(new Claim(AuthenticationClaimTypes.RestaurantIds, "1001"));
                    identity.AddClaim(new Claim(AuthenticationClaimTypes.RestaurantRoles, "1001:2"));
                }
                return Task.FromResult(principal);
            });
            services.AddSingleton(claims.Object);
            services.AddMediatR(config => config.RegisterServicesFromAssemblyContaining<DownloadFileQueryHandler>());
            services.AddScoped<IFileRepository, FileRepository>();
            services.AddScoped<IFileAccessPolicy, FileAccessPolicy>();
            services.AddSingleton<IContractDocumentGenerator>(generator);
            services.AddSingleton(storage.Object);
            services.AddScoped<IRestaurantContractService>(provider =>
            {
                var db = provider.GetRequiredService<ECafeDbContext>();
                var http = provider.GetRequiredService<IHttpContextAccessor>();
                var workflow = new WorkflowActionManager(http, Mock.Of<IMapper>(), provider.GetRequiredService<IConfiguration>(),
                    new BaseRepository<WorkflowActionRule>(db), new UserRestaurantRepository(db),
                    new ReservationRepository(db), new ReservationRefundRepository(db));
                return PackageContractsFor(db, accessor: http, workflowService: workflow);
            });
        });

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var fileRoute = $"/api/v1/files/{approvedCandidate.Id}";
        var approveRoute = $"/api/v1/restaurants/1001/contracts/{pending.Id}/approve";
        var acceptance = new { HasAcceptedContractTerms = true, AcceptanceText = "Synthetic owner approval." };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(fileRoute + "/view")).StatusCode);

        FeedbackHttpActor(client, 1005);
        Assert.Equal(adminOriginal, await client.GetByteArrayAsync($"/api/v1/files/{adminOnly.Id}/download"));
        Assert.False((await client.PostAsJsonAsync(approveRoute, acceptance)).IsSuccessStatusCode);

        FeedbackHttpActor(client, 1006);
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRestaurantId, "1001");
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, ((int)RoleCode.Owner).ToString());
        using var pendingView = await client.GetAsync(fileRoute + "/view");
        Assert.True(pendingView.IsSuccessStatusCode, await pendingView.Content.ReadAsStringAsync());
        var pendingBytes = await pendingView.Content.ReadAsByteArrayAsync();
        if (legacyLogo)
            ContractPdfOfficialReadTests.AssertCurrentLogo(pendingBytes, 1);
        else
            Assert.Equal(originalSnapshot, pendingBytes);
        Assert.True(pendingView.Headers.CacheControl is { Private: true, NoStore: true });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/files/{adminOnly.Id}/view")).StatusCode);

        var beforeApprovalUtc = DateTime.UtcNow;
        using var approval = await client.PostAsJsonAsync(approveRoute, acceptance);
        Assert.True(approval.IsSuccessStatusCode, await approval.Content.ReadAsStringAsync());
        DateTime approvedAt;
        string beforeRead;
        await using (var db = fixture.Context())
        {
            var persisted = await db.RestaurantContracts.SingleAsync(row => row.Id == pending.Id);
            Assert.Equal(approvedCandidate.Id, persisted.OwnerApprovedDocumentFileId);
            Assert.Equal(approvedCandidate.Id, persisted.FileId);
            Assert.Equal(1006, persisted.SignedByUserId);
            approvedAt = Assert.IsType<DateTime>(persisted.SignedAt);
            Assert.InRange(approvedAt, beforeApprovalUtc, DateTime.UtcNow);
            beforeRead = await ReadOfficialDocumentStateAsync(db, pending.Id);
        }

        using var ownerView = await client.GetAsync(fileRoute + "/view");
        ownerView.EnsureSuccessStatusCode();
        Assert.True(ownerView.Headers.CacheControl is { Private: true, NoStore: true });
        Assert.Equal("inline", ownerView.Content.Headers.ContentDisposition?.DispositionType);
        var stamped = await ownerView.Content.ReadAsByteArrayAsync();
        Assert.False(stamped.SequenceEqual(originalSnapshot));
        FeedbackHttpActor(client, 1005);
        using var adminDownload = await client.GetAsync(fileRoute + "/download");
        adminDownload.EnsureSuccessStatusCode();
        Assert.Equal("attachment", adminDownload.Content.Headers.ContentDisposition?.DispositionType);
        var downloaded = await adminDownload.Content.ReadAsByteArrayAsync();
        Assert.False(downloaded.SequenceEqual(originalSnapshot));
        ContractPdfOfficialReadTests.AssertSamePageContent(stamped, downloaded);
        foreach (var bytes in new[] { stamped, downloaded })
        {
            using var pdf = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);
            Assert.Equal(1, pdf.PageCount);
            if (legacyLogo)
            {
                ContractPdfOfficialReadTests.AssertCurrentLogo(bytes, 1);
                Assert.True(pdf.Pages[0].Contents.Elements.Count > 1);
            }
        }
        Assert.Equal(originalSnapshot, original);
        Assert.Same(original, storedResponse.Bytes);
        Assert.Null(storedResponse.FileName);

        await using (var db = fixture.Context())
        {
            Assert.Equal(beforeRead, await ReadOfficialDocumentStateAsync(db, pending.Id));
            var persisted = await db.RestaurantContracts.SingleAsync(row => row.Id == pending.Id);
            persisted.OwnerApprovedDocumentFileId = adminOnly.Id;
            await db.SaveChangesAsync();
        }
        var withoutApproval = await client.GetByteArrayAsync(fileRoute + "/download");
        if (legacyLogo)
        {
            ContractPdfOfficialReadTests.AssertCurrentLogo(withoutApproval, 1);
            using var pdf = PdfReader.Open(new MemoryStream(withoutApproval), PdfDocumentOpenMode.Import);
            Assert.Single(pdf.Pages[0].Contents.Elements);
        }
        else
            Assert.Equal(originalSnapshot, withoutApproval);

        if (legacyLogo)
        {
            storage.Setup(value => value.GetFileAsync(approvedCandidate.Token)).Returns(async () =>
            {
                await using var db = fixture.Context();
                var persisted = await db.RestaurantContracts.SingleAsync(row => row.Id == pending.Id);
                persisted.FileId = null;
                await db.SaveChangesAsync();
                return storedResponse;
            });
            using var detachedRead = await client.GetAsync(fileRoute + "/view");
            Assert.Equal(HttpStatusCode.NotFound, detachedRead.StatusCode);
        }

        var directory = Environment.GetEnvironmentVariable("ECAFE_OWNER_APPROVAL_PREVIEW_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var prefix = legacyLogo ? "official-legacy" : "contract-v3";
            await System.IO.File.WriteAllBytesAsync(Path.Combine(directory, $"{prefix}-pending.pdf"), pendingBytes);
            await System.IO.File.WriteAllBytesAsync(Path.Combine(directory, $"{prefix}-approved.pdf"), stamped);
            if (legacyLogo)
                await System.IO.File.WriteAllBytesAsync(Path.Combine(directory, $"{prefix}-download.pdf"), downloaded);
            var evidence = legacyLogo ? "official-legacy-evidence.json" : "approval-evidence.json";
            await System.IO.File.WriteAllTextAsync(Path.Combine(directory, evidence),
                JsonSerializer.Serialize(new { terms.ContractNumber, ApprovedAtUtc = approvedAt }));
        }
    }

    /// <summary>Faylın oxunmasından əvvəl və sonra müqavilə və audit vəziyyətini eyni ölçüdə müqayisə etmək üçündür.</summary>
    private static async Task<string> ReadOfficialDocumentStateAsync(ECafeDbContext db, int contractId)
    {
        var state = await db.RestaurantContracts.AsNoTracking().Where(value => value.Id == contractId).Select(value => new
        {
            value.RestaurantId, value.ContractNumber, value.FileId, value.OwnerApprovedDocumentFileId,
            value.Amount, value.PackageFee, value.PanoramaCaptureFee, value.CommissionPercent,
            value.StartDate, value.EndDate, value.StatusId, value.SignedAt, value.SignedByUserId,
            value.PackageVersionId, value.PackageNameSnapshot
        }).SingleAsync();
        return JsonSerializer.Serialize(new
        {
            state, files = await db.Set<StoredFile>().CountAsync(), audit = await db.AuditLogs.CountAsync()
        });
    }

    /// <summary>Yalnız sintetik testdə normal sahibkar iş axınına aid qaydanı və məxfi fayl tipini təmin edir.</summary>
    private static async Task ConfigureOwnerApprovalFixtureAsync(ECafeDbContext db, RestaurantContract pending)
    {
        var fileTypeId = (int)FileTypeCode.ContractDocument;
        if (!await db.Set<FileType>().AnyAsync(row => row.Id == fileTypeId))
            db.Set<FileType>().Add(new FileType { Id = fileTypeId, Name = "Contract", Code = "contract-document",
                AllowedExtensions = ".pdf", AllowedMimeTypes = "application/pdf", MaxSizeMb = 10 });
        var permission = (int)PermissionCode.ViewRestaurantContracts;
        foreach (var role in new[] { (int)RoleCode.Owner, (int)RoleCode.SuperAdmin })
            if (!await db.RolePermissions.AnyAsync(row => row.RoleId == role && row.PermissionId == permission))
                db.RolePermissions.Add(new RolePermission { RoleId = role, PermissionId = permission });

        var flow = WorkflowFlowCode.FromStatusType(Domain.Enums.StatusType.Contract);
        if (!await db.Set<WorkflowActionRule>().AnyAsync(row => row.FlowCode == flow && row.StatusId == pending.StatusId &&
            row.RoleId == (int)RoleCode.Owner && row.ActionCode == ContractActionCode.Approve))
            db.Set<WorkflowActionRule>().Add(new WorkflowActionRule { FlowCode = flow, StatusId = pending.StatusId,
                RoleId = (int)RoleCode.Owner, ActionCode = ContractActionCode.Approve, Label = "Approve contract",
                HttpMethod = "POST", EndpointTemplate = "/api/v1/restaurants/{restaurantId}/contracts/{contractId}/approve" });
        db.RestaurantContracts.Add(pending);
    }

    /// <summary>Testdəki ilkin sənədin storage kimliyini ayırır, fayl dəyişməsi etmir.</summary>
    private static StoredFile ContractPdfFile(byte[] bytes, string token)
        => new() { Name = token, Token = token, Extension = ".pdf", Size = bytes.Length,
            FileTypeId = (int)FileTypeCode.ContractDocument, Url = string.Empty, CreatedBy = "1005" };
}
