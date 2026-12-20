using System.Globalization;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Application.Services.ProductAnnouncements;

public sealed partial class ProductAnnouncementManager
{
    public async Task<GetFileResponse> ImageAsync(int id, int version, bool admin, CancellationToken token)
    {
        var row = await ImageRowAsync(id, version, admin, token);
        var fileId = row.ImageFileId ?? throw new NotFoundException(ErrorCode.AnnouncementNotFound);
        var image = await media.ReadAsync(fileId, token);
        var latest = await ImageRowAsync(id, version, admin, token);
        if (latest.ImageFileId != fileId) throw new NotFoundException(ErrorCode.AnnouncementNotFound);
        await media.ValidateExistingAsync(fileId, token);
        return image;
    }

    /// <summary>Storage gözləməsindən əvvəl və sonra canlı sessiya, versiya və eyni auditoriya sərhədini yoxlayır.</summary>
    private async Task<ProductAnnouncement> ImageRowAsync(int id, int version, bool admin, CancellationToken token)
    {
        if (id <= 0 || version <= 0) throw Invalid();
        AnnouncementAudience? audience = null;
        if (admin) await RequireAdminAsync(token);
        else audience = await AudienceAsync(token);
        var row = await repository.Query(value => value.Id == id && value.Version == version)
            .Include(value => value.Roles).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.AnnouncementNotFound);
        if (!admin && (row.PublishedAtUtc is null || row.PublishedAtUtc > Now() || row.ExpiresAtUtc <= Now() ||
            !row.Roles.Any(role => role.RoleId == audience!.RoleId) || !await CanReadTargetAsync(row, audience!, token)))
            throw new NotFoundException(ErrorCode.AnnouncementNotFound);
        return row;
    }

    /// <summary>Yalnız versiyalı qorunan API yolu verir; storage tokeni və faylın özəl URL-i cavaba çıxmır.</summary>
    private static string? ImageUrl(ProductAnnouncement row, bool admin)
        => row.ImageFileId.HasValue
            ? "/" + (admin ? ApiRoutes.ProductAnnouncements.AdminImage : ApiRoutes.ProductAnnouncements.Image)
                .Replace("{id:int}", row.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                + "?version=" + row.Version.ToString(CultureInfo.InvariantCulture)
            : null;
}
