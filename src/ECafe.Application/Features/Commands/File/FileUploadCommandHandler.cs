using AutoMapper;
using ECafe.Shared.Security;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.DTOs.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Repositories.FileType;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using MediatR;
using Microsoft.AspNetCore.Http;
using ECafe.Application.Services.FileValidation;

namespace ECafe.Application.Features.Commands.File
{
    public class FileUploadCommandHandler : IRequestHandler<FileUploadCommand, FileResponse>
    {
        private readonly IMinioService _minioService;
        private readonly IFileRepository _fileRepository;
        private readonly IFileTypeRepository _fileTypeRepository;
        private readonly IFileAccessUrlService _fileAccessUrlService;
        private readonly IImageProcessingService _imageProcessingService;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IMapper _mapper;
        private readonly Services.TablePanoramas.ITablePanoramaAccess? _panoramaAccess;

        public FileUploadCommandHandler(
            IMinioService minioService,
            IFileRepository fileRepository,
            IFileTypeRepository fileTypeRepository,
            IFileAccessUrlService fileAccessUrlService,
            IImageProcessingService imageProcessingService,
            IHttpContextAccessor httpContextAccessor,
            IMapper mapper,
            Services.TablePanoramas.ITablePanoramaAccess? panoramaAccess = null)
        {
            _minioService = minioService;
            _fileRepository = fileRepository;
            _fileTypeRepository = fileTypeRepository;
            _fileAccessUrlService = fileAccessUrlService;
            _imageProcessingService = imageProcessingService;
            _httpContextAccessor = httpContextAccessor;
            _mapper = mapper;
            _panoramaAccess = panoramaAccess;
        }

        public async Task<FileResponse> Handle(FileUploadCommand request, CancellationToken cancellationToken)
        {
            if (request.FileTypeId == (int)FileTypeCode.TablePanorama)
            {
                if (_panoramaAccess is null) throw new ForbiddenException(ErrorCode.AccessDenied);
                await _panoramaAccess.RequireAdminAsync(cancellationToken);
            }
            if (request.FileTypeId == (int)FileTypeCode.PaymentReceipt)
                throw new BusinessRuleException(ErrorCode.ManualPaymentRetired);
            var file = request.File;
            if (file is null || file.Length == 0)
                throw new ArgumentException("File is required.", nameof(request));

            var fileType = await GetFileTypeAsync(request.FileTypeId, cancellationToken);
            if (fileType is null)
                throw new BusinessRuleException(ErrorCode.FileTypeNotFound);

            var uploadPolicy = FileUploadPolicyFactory.FromFileType(fileType);
            var fileTypeCode = ParseFileTypeCode(fileType.Id);
            if (fileTypeCode == FileTypeCode.TablePanorama && fileType.IsPublic)
                throw new BusinessRuleException(ErrorCode.FileTypeNotFound);
            var processedFile = await _imageProcessingService.OptimizeForUploadAsync(
                file,
                uploadPolicy,
                fileTypeCode,
                cancellationToken);

            var token = processedFile.IsOptimized
                ? await _minioService.UploadFileAsync(new UploadGeneratedFileDto
                {
                    Bytes = processedFile.Bytes!,
                    FileName = processedFile.FileName,
                    ContentType = processedFile.ContentType,
                    FileTypeId = fileType.Id
                }, uploadPolicy)
                : await _minioService.UploadFileAsync(new UploadFileDto(file), uploadPolicy);

            var url = fileType.IsPublic && fileType.Id != (int)FileTypeCode.TablePanorama
                ? await _minioService.GenerateFileUrl(token)
                : string.Empty;

            var fileEntity = _mapper.Map<Domain.Entities.File>(new FileMapData
            {
                Token = token,
                FileName = processedFile.FileName,
                Size = processedFile.Size,
                Url = url,
                FileTypeId = fileType.Id
            });
            fileEntity.CreatedBy = GetCurrentUserId().ToString();

            await _fileRepository.Add(fileEntity);
            await _fileRepository.SaveChangesAsync();
            if (fileType.Id == (int)FileTypeCode.TablePanorama)
                await _panoramaAccess!.RequireAdminAsync(cancellationToken);

            fileEntity.FileType = fileType;
            var urls = await _fileAccessUrlService.BuildUrlsAsync(fileEntity, cancellationToken);

            return new FileResponse
            {
                Id = fileEntity.Id,
                Name = fileEntity.Name,
                Extension = fileEntity.Extension,
                Size = fileEntity.Size,
                Url = urls.Url,
                DownloadUrl = urls.DownloadUrl,
                FileTypeId = fileType.Id,
                FileTypeCode = fileType.Code,
                IsPublic = fileType.IsPublic && fileType.Id != (int)FileTypeCode.TablePanorama,
                IsAttached = false
            };
        }

        private async Task<Domain.Entities.FileType?> GetFileTypeAsync(
            int? fileTypeId,
            CancellationToken cancellationToken)
        {
            if (fileTypeId.HasValue)
                return await _fileTypeRepository.GetByIdAsync(fileTypeId.Value);

            return await _fileTypeRepository.GetByTypeAsync(FileTypeCode.TemporaryUpload, cancellationToken);
        }

        /// <summary>Yüklənən faylın sahibini yalnız cari principal-dan oxuyur; etibarsız və sıfır ID-ni rədd edir.</summary>
        private int GetCurrentUserId()
        {
            var userIdClaim = _httpContextAccessor.HttpContext?.User.FindFirst(AuthenticationClaimTypes.UserId)?.Value;
            if (!int.TryParse(userIdClaim, out var userId) || userId <= 0)
                throw new ForbiddenException("User context is required.");

            return userId;
        }

        private static FileTypeCode ParseFileTypeCode(int id)
            => Enum.IsDefined(typeof(FileTypeCode), id)
                ? (FileTypeCode)id
                : FileTypeCode.TemporaryUpload;
    }
}
