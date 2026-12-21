using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.FileType;
using ECafe.Application.Services.FileValidation;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.TablePanoramas;

public sealed class TablePanoramaMedia(IFileRepository files, IFileTypeRepository types,
    IMinioService storage, IPanoramaImageService images)
{
    /// <summary>Faktiki private fayl növündən və ortaq raster büdcəsindən UI üçün texniki limitləri proyeksiya edir.</summary>
    public async Task<TablePanoramaUploadPolicy?> PolicyAsync(CancellationToken token)
    {
        var type = await types.GetByTypeAsync(FileTypeCode.TablePanorama, token);
        if (type is not { IsPublic: false }) return null;
        var policy = FileUploadPolicyFactory.FromFileType(type);
        var extensions = FileUploadValidation.SplitAllowedValues(policy.AllowedExtensions)
            .Select(value => value.ToLowerInvariant())
            .Where(value => value is ".jpg" or ".jpeg" or ".png" or ".webp").ToArray();
        var mimes = FileUploadValidation.SplitAllowedValues(policy.AllowedMimeTypes)
            .Select(value => value.ToLowerInvariant())
            .Where(value => value is "image/jpeg" or "image/png" or "image/webp").ToArray();
        return extensions.Length == 0 || mimes.Length == 0 ? null :
            new(type.Id, FileUploadValidation.GetMaxUploadSizeBytes(policy), extensions, mimes, images.MaxDimension, images.MaxPixels, "equirectangular");
    }

    /// <summary>Saxlanmış rasteri transaction xaricində həqiqi dekoderlə yoxlayıb bağlama üçün dəyişməz fayl identikliyini götürür.</summary>
    public async Task<TablePanoramaValidatedImage> InspectAsync(int id, CancellationToken token)
    {
        var file = await FileAsync(id, token);
        var result = await ReadAsync(id, token);
        var type = await types.GetByTypeAsync(FileTypeCode.TablePanorama, token);
        using var stream = new MemoryStream(result.Bytes, writable: false);
        var input = new FormFile(stream, 0, stream.Length, "File", result.FileName!) { Headers = new HeaderDictionary(), ContentType = result.ContentType };
        var inspected = await images.PrepareAsync(input, FileUploadPolicyFactory.FromFileType(type!), token);
        return new(id, file.Token, file.Size, file.Extension, inspected.Width, inspected.Height);
    }

    /// <summary>Fayl sətrini kilidləyir; cleanup, başqa masa və dəyişmiş metadata ilə yarışda yeni bağlamanı rədd edir.</summary>
    public async Task AttachAsync(TablePanoramaValidatedImage expected, int actor, CancellationToken token)
    {
        await files.AcquireWriteLockAsync(expected.FileId, token);
        var file = await files.GetAttachableByIdAsync(expected.FileId);
        if (file is null || file.CreatedBy != actor.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            file.FileTypeId != (int)FileTypeCode.TablePanorama || file.Token != expected.Token ||
            file.Size != expected.Size || file.Extension != expected.Extension)
            throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);
        await FileAsync(file.Id, token);
    }

    /// <summary>Private storage-dan ölçü/MIME/signature uyğun baytları oxuyur; raw storage URL-i yaratmır.</summary>
    public async Task<GetFileResponse> ReadAsync(int id, CancellationToken token)
    {
        var file = await FileAsync(id, token);
        var type = await types.GetByTypeAsync(FileTypeCode.TablePanorama, token);
        var policy = FileUploadPolicyFactory.FromFileType(type!);
        var result = await storage.GetFileAsync(file.Token);
        token.ThrowIfCancellationRequested();
        if (result.Bytes.LongLength != file.Size)
            throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        var name = "panorama-" + id + file.Extension.ToLowerInvariant();
        var mime = FileUploadValidation.ValidateFileNameAndContentType(name, result.ContentType, policy);
        if (mime is not ("image/jpeg" or "image/png" or "image/webp"))
            throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        using var stream = new MemoryStream(result.Bytes, writable: false);
        await FileUploadValidation.ValidateSignatureAsync(new FormFile(stream, 0, stream.Length, "image", name), mime, token);
        await FileAsync(id, token);
        return new(result.Bytes, mime, name);
    }

    /// <summary>Saxlanmış faylın həqiqi private məqsədini və cari upload siyasətinə uyğunluğunu yoxlayır; public növə fallback etmir.</summary>
    private async Task<Domain.Entities.File> FileAsync(int id, CancellationToken token)
    {
        var file = await files.Query(row => row.Id == id).SingleOrDefaultAsync(token);
        var policy = await PolicyAsync(token);
        if (file is null || policy is null || file.FileTypeId != policy.FileTypeId ||
            file.Size <= 0 || file.Size > policy.MaxBytes || !policy.Extensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
            throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        return file;
    }
}
