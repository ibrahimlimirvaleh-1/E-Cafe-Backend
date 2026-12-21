using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using MediatR;

namespace ECafe.Application.Features.Queries.File
{
    public class DownloadFileQueryHandler : IRequestHandler<DownloadFileQuery, GetFileResponse>
    {
        private readonly IFileRepository _fileRepository;
        private readonly IMinioService _minioService;
        private readonly IFileAccessPolicy _fileAccessPolicy;

        public DownloadFileQueryHandler(
            IFileRepository fileRepository,
            IMinioService minioService,
            IFileAccessPolicy fileAccessPolicy)
        {
            _fileRepository = fileRepository;
            _minioService = minioService;
            _fileAccessPolicy = fileAccessPolicy;
        }

        public async Task<GetFileResponse> Handle(DownloadFileQuery request, CancellationToken cancellationToken)
        {
            if (request.FileId <= 0)
                throw new BadRequestException(ErrorCode.BadRequest);

            var file = await _fileRepository.GetWithUsageByIdAsync(request.FileId);
            if (file is null)
                throw new NotFoundException(ErrorCode.FileNotFound);

            await _fileAccessPolicy.EnsureCurrentUserCanAccessAsync(file);

            var panorama = file.FileTypeId == (int)FileTypeCode.TablePanorama;
            var storageToken = file.Token;
            var response = await _minioService.GetFileAsync(storageToken);
            if (panorama)
                await EnsurePanoramaStillReadableAsync(file.Id, storageToken, cancellationToken);
            response.FileName = $"{file.Name}{file.Extension}";
            return response;
        }

        /// <summary>Storage gözləməsindən sonra private panoramanın cari fayl kimliyini, bağlanmamasını və canlı admin hüququnu yenidən yoxlayır; storage üçün DB kilidi saxlamır.</summary>
        private async Task EnsurePanoramaStillReadableAsync(int fileId, string storageToken, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = await _fileRepository.Query(row => row.Id == fileId)
                .Include(row => row.FileType).SingleOrDefaultAsync(cancellationToken);
            if (current is null || current.FileTypeId != (int)FileTypeCode.TablePanorama ||
                current.FileType is not { IsPublic: false } || current.Token != storageToken ||
                await _fileRepository.IsAttachedAsync(fileId))
                throw new NotFoundException(ErrorCode.FileNotFound);

            await _fileAccessPolicy.EnsureCurrentUserCanAccessAsync(current);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
