using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.DTOs.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.FileType;
using ECafe.Application.Services.FileValidation;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Feedback;

public sealed class CustomerFeedbackMedia(IFileRepository files, IFileTypeRepository types, IMinioService storage)
{
    public async Task<FeedbackImagePolicy?> PolicyAsync(CancellationToken token)
        => Policy(await types.GetByTypeAsync(FileTypeCode.TemporaryUpload, token));

    public async Task ValidateAsync(int id, int actor, CancellationToken token)
    {
        if (id <= 0) throw new BadRequestException(ErrorCode.FeedbackInvalid);
        await files.AcquireWriteLockAsync(id, token);
        var file = await files.GetAttachableByIdAsync(id);
        if (file is null || !Accepts(file, await PolicyAsync(token)) || !FileAttachmentPolicy.CanAttachImage(file, actor, false))
            throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);
    }

    public async Task<GetFileResponse> ReadAsync(int id, CancellationToken token)
    {
        var file = await files.Query(row => row.Id == id).SingleOrDefaultAsync(token);
        var type = await types.GetByTypeAsync(FileTypeCode.TemporaryUpload, token);
        if (file is null || !Accepts(file, Policy(type))) throw new NotFoundException(ErrorCode.FeedbackNotFound);
        var result = await storage.GetFileAsync(file.Token);
        token.ThrowIfCancellationRequested();
        try
        {
            var policy = FileUploadPolicyFactory.FromFileType(type!);
            if (result.Bytes.Length == 0 || !FileUploadValidation.IsImageContentType(result.ContentType))
                throw new NotFoundException(ErrorCode.FeedbackNotFound);
            FileUploadValidation.EnsureSizeIsAllowed(result.Bytes.LongLength, policy);
            var name = "feedback-" + id + file.Extension.ToLowerInvariant();
            var mime = FileUploadValidation.ValidateFileNameAndContentType(name, result.ContentType, policy);
            using var stream = new MemoryStream(result.Bytes, writable: false);
            await FileUploadValidation.ValidateSignatureAsync(new FormFile(stream, 0, stream.Length, "image", name), mime, token);
            return new(result.Bytes, mime, name);
        }
        catch (BusinessRuleException) { throw new NotFoundException(ErrorCode.FeedbackNotFound); }
    }

    public async Task RecheckAsync(int id, CancellationToken token)
    {
        var file = await files.Query(row => row.Id == id).SingleOrDefaultAsync(token);
        if (file is null || !Accepts(file, await PolicyAsync(token))) throw new NotFoundException(ErrorCode.FeedbackNotFound);
    }

    /// <summary>Mövcud özəl upload tipinin faktiki ölçü və format qaydasını image-only metadata-ya çevirir.</summary>
    private static FeedbackImagePolicy? Policy(Domain.Entities.FileType? type)
    {
        if (type is not { IsPublic: false }) return null;
        var policy = FileUploadPolicyFactory.FromFileType(type);
        var extensions = FileUploadValidation.SplitAllowedValues(policy.AllowedExtensions).Select(value => value.ToLowerInvariant())
            .Where(FileAttachmentPolicy.ImageExtensions.Contains).ToArray();
        var mimes = FileUploadValidation.SplitAllowedValues(policy.AllowedMimeTypes).Where(FileUploadValidation.IsImageContentType)
            .Select(value => value.ToLowerInvariant()).ToArray();
        return extensions.Length == 0 || mimes.Length == 0 ? null : new(type.Id, FileUploadValidation.GetMaxUploadSizeBytes(policy), extensions, mimes);
    }

    /// <summary>Başqa fayl təyinatı, public, sənəd və sıfır/uyğunsuz ölçülü fayla fallback etmir.</summary>
    private static bool Accepts(Domain.Entities.File file, FeedbackImagePolicy? policy)
        => policy != null && file.FileTypeId == policy.FileTypeId && file.Size > 0 && file.Size <= policy.MaximumBytes &&
            policy.Extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase);
}
