using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Routes;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.RestaurantCampaigns;

public sealed partial class RestaurantCampaignManager(IBaseRepository<RestaurantCampaign> repository,
    IRestaurantCampaignAccess access, IRestaurantRepository restaurants, IUserRefreshTokenRepository sessions,
    IFileRepository files, IApplicationDbTransactionFactory transactions, IAuditLogService audit,
    IMinioService storage, TimeProvider clock, ICampaignPublicationWriter publications) : IRestaurantCampaignService
{
    public async Task<ManagerCampaign> CreateAsync(int restaurantId, CampaignCreateRequest request, CancellationToken token)
    {
        var actor = await access.RequireManagerAsync(restaurantId, token);
        if (request is null || request.RequestId == Guid.Empty || request.ImageFileId is <= 0) throw Invalid();
        var text = RestaurantCampaignPolicy.Normalize(request.Title, request.Body);
        var translations = NormalizeTranslations(request.Translations);
        var fingerprint = Fingerprint(text.Title, text.Body, request.ImageFileId, translations);
        await using var transaction = await BeginWriteAsync(restaurantId, actor, token);
        var existing = await repository.Query(row => row.RestaurantId == restaurantId && row.RequestId == request.RequestId)
            .Include(row => row.Translations).SingleOrDefaultAsync(token);
        if (existing is not null)
        {
            if (existing.CreationFingerprint != fingerprint) throw new BusinessRuleException(ErrorCode.CampaignRequestConflict);
            await transaction.CommitAsync(token);
            return Map(existing);
        }
        var image = await AttachImageAsync(request.ImageFileId, actor, token);
        var row = new RestaurantCampaign
        {
            RestaurantId = restaurantId, RequestId = request.RequestId, CreationFingerprint = fingerprint,
            Title = text.Title, Body = text.Body, ImageFileId = image?.Id, CreatedAt = Now(), CreatedByUserId = actor
        };
        ApplyTranslations(row, translations);
        await repository.Add(row);
        await repository.SaveChangesAsync();
        await AuditAsync(row, AuditActions.RestaurantCampaignCreated);
        await transaction.CommitAsync(token);
        return Map(row);
    }

    public async Task<ManagerCampaign> UpdateAsync(int restaurantId, int campaignId, CampaignUpdateRequest request, CancellationToken token)
    {
        var actor = await access.RequireManagerAsync(restaurantId, token);
        if (request is null || request.ImageFileId is <= 0) throw Invalid();
        var text = RestaurantCampaignPolicy.Normalize(request.Title, request.Body);
        var translations = NormalizeTranslations(request.Translations);
        await using var transaction = await BeginWriteAsync(restaurantId, actor, token);
        var row = await FindTrackedAsync(restaurantId, campaignId, token);
        EnsureVersion(row, request.ExpectedVersion);
        if (request.ImageFileId != row.ImageFileId)
            row.ImageFileId = (await AttachImageAsync(request.ImageFileId, actor, token))?.Id;
        row.Title = text.Title;
        row.Body = text.Body;
        ApplyTranslations(row, translations);
        Stamp(row, actor);
        await SaveAsync(row, AuditActions.RestaurantCampaignUpdated);
        await transaction.CommitAsync(token);
        return Map(row);
    }

    public async Task<ManagerCampaign> SetPublishedAsync(int restaurantId, int campaignId, CampaignVersionRequest request, bool publish, CancellationToken token)
    {
        var actor = await access.RequireManagerAsync(restaurantId, token);
        if (request is null) throw Invalid();
        await using var transaction = await BeginWriteAsync(restaurantId, actor, token);
        var row = await FindTrackedAsync(restaurantId, campaignId, token);
        EnsureVersion(row, request.ExpectedVersion);
        if (row.IsPublished != publish)
        {
            row.IsPublished = publish;
            row.PublishedAt = publish ? Now() : null;
            Stamp(row, actor);
            row.PublicationVersion = publish ? row.Version : null;
            if (publish) await publications.EnqueueAsync(row, token);
            await SaveAsync(row, publish ? AuditActions.RestaurantCampaignPublished : AuditActions.RestaurantCampaignUnpublished);
        }
        await transaction.CommitAsync(token);
        return Map(row);
    }

    /// <summary>Hesab və restoran yazılarını mövcud kilidlərlə ardıcıllaşdırır, gözləmədən sonra canlı icazəni yenidən yoxlayır.</summary>
    private async Task<IApplicationDbTransaction> BeginWriteAsync(int restaurantId, int actor, CancellationToken token)
    {
        var transaction = await transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, token);
        try
        {
            await sessions.AcquireUserLockAsync(actor);
            await restaurants.AcquireScheduleLockAsync(restaurantId, token);
            await access.RequireManagerAsync(restaurantId, token);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    /// <summary>Yalnız yükləyicinin sərbəst, özəl və mövcud şəkil limitlərindən keçmiş faylını kilid altında bağlayır.</summary>
    private async Task<Domain.Entities.File?> AttachImageAsync(int? fileId, int actor, CancellationToken token)
    {
        if (!fileId.HasValue) return null;
        await files.AcquireWriteLockAsync(fileId.Value, token);
        var file = await files.GetAttachableByIdAsync(fileId.Value);
        if (file is null || file.FileTypeId != (int)FileTypeCode.TemporaryUpload || file.Size <= 0 || file.Size > 10 * 1024 * 1024 ||
            !FileAttachmentPolicy.CanAttachImage(file, actor, false))
            throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);
        return file;
    }

    /// <summary>Restoranı uyğun gəlməyən ID üçün obyektin mövcudluğunu açıqlamır.</summary>
    private async Task<RestaurantCampaign> FindTrackedAsync(int restaurantId, int campaignId, CancellationToken token)
        => await repository.QueryTracked(row => row.RestaurantId == restaurantId && row.Id == campaignId)
            .Include(row => row.Translations).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.CampaignNotFound);

    /// <summary>Yeni məzmun və ya yayım əməliyyatı köhnə versiyanı səssiz əvəz edə bilmir.</summary>
    private static void EnsureVersion(RestaurantCampaign row, int version)
    {
        if (version <= 0) throw Invalid();
        if (row.Version != version) throw new BusinessRuleException(ErrorCode.CampaignChanged);
        if (row.Version == int.MaxValue) throw Invalid();
    }

    /// <summary>Dəyişiklik versiyasını artırır və menecerin server vaxtını qeyd edir.</summary>
    private void Stamp(RestaurantCampaign row, int actor)
    {
        row.Version++;
        row.UpdatedAt = Now();
        row.UpdatedByUserId = actor;
    }

    /// <summary>EF konfliktini sabit API xətasına çevirir; audit eyni transaction daxilində saxlanır.</summary>
    private async Task SaveAsync(RestaurantCampaign row, string action)
    {
        try { await repository.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.CampaignChanged); }
        await AuditAsync(row, action);
    }

    /// <summary>Auditə yalnız identifikator və versiya yazır; kampaniya mətni və fayl tokeni loglanmır.</summary>
    private Task AuditAsync(RestaurantCampaign row, string action)
        => audit.RecordRestaurantActionAsync(row.RestaurantId, action,
            new { campaignId = row.Id, version = row.Version, selectedRoleId = (int)RoleCode.Manager },
            entityType: AuditEntityTypes.RestaurantCampaign, entityId: row.Id);

    /// <summary>Əlavə dilləri normallaşdırılmış niyyətə bağlayır; tərcüməsiz əvvəlki sorğuların hash formatını dəyişmir.</summary>
    private static string Fingerprint(string title, string body, int? fileId, IReadOnlyList<CampaignTranslation>? translations)
    {
        var content = translations is { Count: > 0 }
            ? JsonSerializer.Serialize(new { title, body, fileId, translations })
            : JsonSerializer.Serialize(new { title, body, fileId });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }

    /// <summary>Server saatını UTC olaraq saxlayır; avtomatik bitmə və ya yayım planlaması yaratmır.</summary>
    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    /// <summary>Müqavilədəki etibarsız giriş hallarını vahid 400 xətasına çevirir.</summary>
    private static BadRequestException Invalid() => new(ErrorCode.CampaignInvalid);

    /// <summary>Menecerə özəl storage tokeni və başqa restoran məlumatı vermədən cari vəziyyəti qaytarır.</summary>
    private static ManagerCampaign Map(RestaurantCampaign row)
        => new(row.Id, row.RestaurantId, row.Title, row.Body, row.ImageFileId,
            row.ImageFileId.HasValue ? RestaurantCampaignRoutes.ImageUrl(row.RestaurantId, row.Id, false) : null,
            row.IsPublished, row.Version, Offset(row.CreatedAt), NullableOffset(row.UpdatedAt), NullableOffset(row.PublishedAt), TranslationEntries(row));

    /// <summary>Npgsql və test providerlərinin DateTime.Kind fərqini açıq UTC ISO cavabına normallaşdırır.</summary>
    private static DateTimeOffset Offset(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    /// <summary>Baş verməmiş dəyişiklik və yayım tarixlərini süni tarixlə əvəz etmir.</summary>
    private static DateTimeOffset? NullableOffset(DateTime? value) => value.HasValue ? Offset(value.Value) : null;
}
