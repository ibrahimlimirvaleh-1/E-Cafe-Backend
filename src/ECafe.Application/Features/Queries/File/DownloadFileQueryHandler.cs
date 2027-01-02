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
            if (file.FileTypeId == (int)FileTypeCode.ContractDocument)
            {
                file = await RevalidateContractDownloadAsync(file, storageToken, cancellationToken);
                if (file.RestaurantContracts.Count == 1 && response.ContentType == "application/pdf")
                {
                    var contract = file.RestaurantContracts.Single();
                    var approvedAt = contract.OwnerApprovedDocumentFileId == file.Id && contract.SignedByUserId.HasValue
                        ? contract.SignedAt : null;
                    bytes = _contractDocuments.PrepareOfficialRead(bytes, contract.ContractNumber, approvedAt);
                }
            }
            return new GetFileResponse(bytes, response.ContentType, $"{file.Name}{file.Extension}", response.Url);
        }

        /// <summary>Fayl anbarındakı oxuma bitəndə eyni müqavilələrin bağlı qaldığını və baxış hüququnun qüvvədə olduğunu yenidən yoxlayır.</summary>
        private async Task<Domain.Entities.File> RevalidateContractDownloadAsync(Domain.Entities.File original, string storageToken, CancellationToken token)
        {
            var current = await _fileRepository.GetCurrentDownloadUsageAsync(original.Id, token);
            if (current is null || current.Token != storageToken || current.FileTypeId != original.FileTypeId ||
                current.FileType is not { IsPublic: false } || current.RestaurantContracts.Count == 0 ||
                current.RestaurantCampaigns.Count != 0 ||
                !original.RestaurantContracts.Select(row => (row.Id, row.RestaurantId)).ToHashSet()
                    .SetEquals(current.RestaurantContracts.Select(row => (row.Id, row.RestaurantId))))
                throw new NotFoundException(ErrorCode.FileNotFound);

            await _fileAccessPolicy.EnsureCurrentUserCanAccessAsync(current);
            token.ThrowIfCancellationRequested();
            return current;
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
