using System.Globalization;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Application.Routes;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.RestaurantCampaigns;

public sealed partial class RestaurantCampaignManager
{
    public async Task<ManagerCampaignPage> PageAsync(int restaurantId, int? beforeId, CancellationToken token)
    {
        await access.RequireManagerAsync(restaurantId, token);
        ValidateCursor(beforeId);
        var rows = await PageQuery(restaurantId, beforeId).Take(RestaurantCampaignPolicy.PageSize + 1).ToListAsync(token);
        await access.RequireManagerAsync(restaurantId, token);
        var items = rows.Take(RestaurantCampaignPolicy.PageSize).Select(Map).ToArray();
        var more = rows.Count > items.Length;
        return new(items, more, more ? items[^1].Id : null,
            new(RestaurantCampaignPolicy.MaximumTitleLength, RestaurantCampaignPolicy.MaximumBodyLength));
    }

    public async Task<ManagerCampaign> GetAsync(int restaurantId, int campaignId, CancellationToken token)
    {
        await access.RequireManagerAsync(restaurantId, token);
        var row = await repository.Query(row => row.RestaurantId == restaurantId && row.Id == campaignId)
            .Include(row => row.Translations).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.CampaignNotFound);
        await access.RequireManagerAsync(restaurantId, token);
        return Map(row);
    }

    public async Task<ManagerCampaign> ByRequestAsync(int restaurantId, Guid requestId, CancellationToken token)
    {
        await access.RequireManagerAsync(restaurantId, token);
        if (requestId == Guid.Empty) throw Invalid();
        var row = await repository.Query(row => row.RestaurantId == restaurantId && row.RequestId == requestId)
            .Include(row => row.Translations).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.CampaignNotFound);
        await access.RequireManagerAsync(restaurantId, token);
        return Map(row);
    }

    public async Task<PublicCampaignPage> PublicPageAsync(int restaurantId, int? beforeId, CancellationToken token)
    {
        await access.RequirePublicAsync(restaurantId, token);
        ValidateCursor(beforeId);
        var languageId = TranslationPolicy.LanguageId(CultureInfo.CurrentUICulture.Name);
        var rows = await PageQuery(restaurantId, beforeId).Where(row => row.IsPublished)
            .Take(RestaurantCampaignPolicy.PageSize + 1)
            .Select(row => new
            {
                row.Id, row.RestaurantId, row.Title, row.Body, row.ImageFileId, row.PublishedAt,
                Translation = row.Translations.Where(value => value.LanguageId == languageId &&
                        value.LanguageId != TranslationPolicy.DefaultLanguageId && value.Language.IsActive)
                    .Select(value => new { value.Title, value.Body }).FirstOrDefault()
            }).ToListAsync(token);
        await access.RequirePublicAsync(restaurantId, token);
        var items = rows.Take(RestaurantCampaignPolicy.PageSize).Select(row => new PublicCampaign(row.Id, row.RestaurantId,
            row.Translation?.Title ?? row.Title, row.Translation?.Body ?? row.Body,
            row.ImageFileId.HasValue ? RestaurantCampaignRoutes.ImageUrl(row.RestaurantId, row.Id, true) : null,
            Offset(row.PublishedAt!.Value))).ToArray();
        var more = rows.Count > items.Length;
        return new(items, more, more ? items[^1].Id : null);
    }

    public async Task<GetFileResponse> ImageAsync(int restaurantId, int campaignId, bool isPublic, CancellationToken token)
    {
        if (isPublic) await access.RequirePublicAsync(restaurantId, token);
        else await access.RequireManagerAsync(restaurantId, token);
        var file = await repository.Query(row => row.RestaurantId == restaurantId && row.Id == campaignId && (!isPublic || row.IsPublished))
            .Where(row => row.ImageFile != null).Select(row => row.ImageFile!).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.CampaignNotFound);
        var result = await storage.GetFileAsync(file.Token);
        token.ThrowIfCancellationRequested();
        // Xarici storage gözləməsi zamanı yayım və ya hüquq dəyişərsə köhnə şəkil cavabını buraxmır.
        if (isPublic) await access.RequirePublicAsync(restaurantId, token);
        else await access.RequireManagerAsync(restaurantId, token);
        if (!await repository.Query(row => row.RestaurantId == restaurantId && row.Id == campaignId &&
                row.ImageFileId == file.Id && (!isPublic || row.IsPublished)).AnyAsync(token))
            throw new NotFoundException(ErrorCode.CampaignNotFound);
        return result;
    }

    /// <summary>ID üzrə sabit keyset səhifələməsi yalnız soruşulan restoran daxilində tətbiq olunur.</summary>
    private IOrderedQueryable<Domain.Entities.RestaurantCampaign> PageQuery(int restaurantId, int? beforeId)
        => repository.Query(row => row.RestaurantId == restaurantId && (!beforeId.HasValue || row.Id < beforeId.Value))
            .Include(row => row.Translations)
            .OrderByDescending(row => row.Id);

    /// <summary>Etibarsız cursor-u ilk səhifə kimi şərh edib gizli fallback yaratmır.</summary>
    private static void ValidateCursor(int? beforeId)
    {
        if (beforeId is <= 0) throw Invalid();
    }
}
