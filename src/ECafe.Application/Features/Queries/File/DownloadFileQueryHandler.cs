using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.Repositories.File;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Application.Services.RestaurantContract.Abstract;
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
        private readonly IContractDocumentGenerator _contractDocuments;

        public DownloadFileQueryHandler(
            IFileRepository fileRepository,
            IMinioService minioService,
            IFileAccessPolicy fileAccessPolicy,
            IContractDocumentGenerator contractDocuments)
        {
            _fileRepository = fileRepository;
            _minioService = minioService;
            _fileAccessPolicy = fileAccessPolicy;
            _contractDocuments = contractDocuments;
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
            var bytes = response.Bytes;
            if (file.FileTypeId == (int)FileTypeCode.ContractDocument && file.FileType is { IsPublic: false } &&
                file.RestaurantContracts.Count == 1 && response.ContentType == "application/pdf")
                bytes = await PrepareContractReadAsync(file, bytes, cancellationToken);
            return new GetFileResponse(bytes, response.ContentType, $"{file.Name}{file.Extension}", response.Url);
        }

        /// <summary>Storage oxunuşundan sonra eyni məxfi müqaviləni və canlı icazəni yoxlayır, PDF cavabını yazısız hazırlayır.</summary>
        private async Task<byte[]> PrepareContractReadAsync(Domain.Entities.File file, byte[] original, CancellationToken token)
        {
            var contract = file.RestaurantContracts.Single();
            var current = await _fileRepository.Query(value => value.Id == file.Id && value.Token == file.Token &&
                    value.FileTypeId == (int)FileTypeCode.ContractDocument && !value.FileType!.IsPublic)
                .SelectMany(value => value.RestaurantContracts)
                .Select(value => new
                {
                    value.Id, value.RestaurantId, value.ContractNumber,
                    ApprovedAt = value.OwnerApprovedDocumentFileId == file.Id && value.SignedByUserId.HasValue ? value.SignedAt : null
                })
                .Take(2).ToListAsync(token);
            if (current.Count != 1 || current[0].Id != contract.Id || current[0].RestaurantId != contract.RestaurantId)
                throw new NotFoundException(ErrorCode.FileNotFound);

            await _fileAccessPolicy.EnsureCurrentUserCanAccessAsync(file);
            token.ThrowIfCancellationRequested();
            return _contractDocuments.PrepareOfficialRead(original, current[0].ContractNumber, current[0].ApprovedAt);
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
