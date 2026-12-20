using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.ProductAnnouncements;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.FileType;
using ECafe.Application.Services.FileValidation;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.ProductAnnouncements;

public sealed class ProductAnnouncementMedia(IFileRepository files, IFileTypeRepository types, IMinioService storage) : IProductAnnouncementMedia
{
    public async Task<AnnouncementImagePolicy?> PolicyAsync(CancellationToken token)
    {
        var type = await UploadTypeAsync(token);
        if (type is null) return null;
        var policy = FileUploadPolicyFactory.FromFileType(type);
        var extensions = FileUploadValidation.SplitAllowedValues(policy.AllowedExtensions)
            .Select(value => value.ToLowerInvariant()).Where(FileAttachmentPolicy.ImageExtensions.Contains).ToArray();
        var contentTypes = FileUploadValidation.SplitAllowedValues(policy.AllowedMimeTypes)
            .Where(FileUploadValidation.IsImageContentType).Select(value => value.ToLowerInvariant()).ToArray();
        return extensions.Length == 0 || contentTypes.Length == 0 ? null
            : new(type.Id, FileUploadValidation.GetMaxUploadSizeBytes(policy), extensions, contentTypes);
    }

    public async Task ValidateAttachmentAsync(int fileId, int actor, CancellationToken token)
    {
        await files.AcquireWriteLockAsync(fileId, token);
        var file = await files.GetAttachableByIdAsync(fileId);
        var policy = await PolicyAsync(token);
        if (file is null || !Accepts(file, policy) || !FileAttachmentPolicy.CanAttachImage(file, actor, false))
            throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);
    }

    public async Task ValidateExistingAsync(int fileId, CancellationToken token)
    {
        var file = await files.Query(value => value.Id == fileId).SingleOrDefaultAsync(token);
        if (file is null || !Accepts(file, await PolicyAsync(token)))
            throw new NotFoundException(ErrorCode.AnnouncementNotFound);
    }

    public async Task<GetFileResponse> ReadAsync(int fileId, CancellationToken token)
    {
        var file = await files.Query(value => value.Id == fileId).SingleOrDefaultAsync(token);
        var type = await UploadTypeAsync(token);
        if (file is null || type is null || !Accepts(file, await PolicyAsync(token)))
            throw new NotFoundException(ErrorCode.AnnouncementNotFound);
        var result = await storage.GetFileAsync(file.Token);
        token.ThrowIfCancellationRequested();
        try
        {
            var policy = FileUploadPolicyFactory.FromFileType(type);
            if (result.Bytes.Length == 0 || !FileUploadValidation.IsImageContentType(result.ContentType))
                throw new NotFoundException(ErrorCode.AnnouncementNotFound);
            FileUploadValidation.EnsureSizeIsAllowed(result.Bytes.LongLength, policy);
            var name = "announcement-" + fileId + file.Extension.ToLowerInvariant();
            var mime = FileUploadValidation.ValidateFileNameAndContentType(name, result.ContentType, policy);
            using var stream = new MemoryStream(result.Bytes, writable: false);
            await FileUploadValidation.ValidateSignatureAsync(new FormFile(stream, 0, stream.Length, "image", name), mime, token);
            return new(result.Bytes, mime, name);
        }
        catch (BusinessRuleException) { throw new NotFoundException(ErrorCode.AnnouncementNotFound); }
    }

    /// <summary>Metadata və bağlama üçün yalnız mövcud özəl müvəqqəti upload tipini götürür; public fayla fallback etmir.</summary>
    private async Task<Domain.Entities.FileType?> UploadTypeAsync(CancellationToken token)
    {
        var type = await types.GetByTypeAsync(FileTypeCode.TemporaryUpload, token);
        return type is { IsPublic: false } ? type : null;
    }

    /// <summary>Hazır upload qaydalarını metadata ilə eyniləşdirir; SVG, sənəd və ölçüsüz/sıfır fayl qəbul etmir.</summary>
    private static bool Accepts(Domain.Entities.File file, AnnouncementImagePolicy? policy)
        => policy is not null && file.FileTypeId == policy.FileTypeId && file.Size > 0 && file.Size <= policy.MaximumBytes &&
            policy.Extensions.Contains(file.Extension.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase);
}
