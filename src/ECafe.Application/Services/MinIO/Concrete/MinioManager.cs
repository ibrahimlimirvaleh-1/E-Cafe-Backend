using AutoMapper;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.File;
using ECafe.Application.Services;
using ECafe.Application.Services.FileValidation;
using ECafe.Application.Services.MinIO.Abstracts;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;

namespace ECafe.Infrastructure.Services.MinIO
{
    public class MinioManager : BaseManager, IMinioService
    {
        private const int MaxBufferedDownloadBytes = 32 * 1024 * 1024;
        private readonly IMinioClient _minioClient;
        private readonly string _bucket;
        private readonly string? _publicBaseUrl;
        private readonly ILogger<MinioManager> _logger;
        private bool _bucketExists;
        private readonly SemaphoreSlim _bucketLock = new(1, 1);

        public MinioManager(IHttpContextAccessor httpContextAccessor,
                            IMapper mapper,
                            IConfiguration configuration,
                            ILogger<MinioManager> logger)
                            : base(httpContextAccessor, mapper, configuration)
        {
            _logger = logger;
            _bucket = configuration["Minio:BucketName"]
                ?? throw new InvalidOperationException("Minio:BucketName is not configured.");
            _publicBaseUrl = configuration["FileStorage:PublicBaseUrl"]?.TrimEnd('/');
            var endpoint = configuration["Minio:Endpoint"]
                ?? throw new InvalidOperationException("Minio:Endpoint is not configured.");
            var accessKey = configuration["Minio:AccessKey"]
                ?? throw new InvalidOperationException("Minio:AccessKey is not configured.");
            var secretKey = configuration["Minio:SecretKey"]
                ?? throw new InvalidOperationException("Minio:SecretKey is not configured.");

            var useSsl = bool.TryParse(configuration["MinIO:UseSSL"], out var parsedUseSsl) && parsedUseSsl;

            _minioClient = new MinioClient()
                .WithEndpoint(endpoint)
                .WithCredentials(accessKey, secretKey)
                .WithSSL(useSsl)
                .Build();
        }



        /// <summary>Obyektin ölçüsünü əvvəl yoxlayır və onu ikinci tam nüsxə yaratmadan məhdud buferə oxuyur.</summary>
        public async Task<GetFileResponse> GetFileAsync(string token)
        {
            ValidateFileToken(token);
            var cancellationToken = HttpContextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None;

            return await ExecuteMinioAsync("download file", async () =>
            {
                await EnsureBucketExistsAsync(cancellationToken);

                var status = await _minioClient.StatObjectAsync(new StatObjectArgs()
                    .WithBucket(_bucket)
                    .WithObject(token), cancellationToken);
                if (status is null)
                    throw new NotFoundException(ErrorCode.FileNotFound);
                if (status.Size is < 0 or > MaxBufferedDownloadBytes)
                    throw new ServiceUnavailableException(ErrorCode.FileStorageUnavailable);

                byte[]? contents = null;
                var getObjectArgs = new GetObjectArgs()
                    .WithBucket(_bucket)
                    .WithObject(token)
                    .WithCallbackStream(async (stream, readToken) =>
                    {
                        var buffer = GC.AllocateUninitializedArray<byte>((int)status.Size);
                        await stream.ReadExactlyAsync(buffer.AsMemory(), readToken);
                        if (await stream.ReadAsync(new byte[1].AsMemory(), readToken) != 0)
                            throw new IOException("Stored object exceeded its declared size.");
                        contents = buffer;
                    });

                await _minioClient.GetObjectAsync(getObjectArgs, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (contents is null)
                    throw new IOException("Stored object content was not read.");
                return new GetFileResponse(contents, status.ContentType);
            }, token);
        }

        public async Task<string> UploadFileAsync(UploadFileDto request)
            => await UploadFileAsync(request, DefaultUploadPolicy);

        public async Task<string> UploadFileAsync(UploadFileDto request, FileUploadPolicy policy)
        {
            if (request.File is null || request.File.Length == 0)
                throw new ArgumentException("File is required.", nameof(request));

            FileUploadValidation.EnsureSizeIsAllowed(request.File.Length, policy);

            var contentType = FileUploadValidation.ValidateFileNameAndContentType(
                request.File.FileName,
                request.File.ContentType,
                policy);
            await FileUploadValidation.ValidateSignatureAsync(request.File, contentType);

            return await ExecuteMinioAsync("upload file", async () =>
            {
                await EnsureBucketExistsAsync();

                var filename = Guid.NewGuid().ToString();
                await using var filestream = request.File.OpenReadStream();

                var putObjectArgs = new PutObjectArgs()
                    .WithBucket(_bucket)
                    .WithObject(filename)
                    .WithStreamData(filestream)
                    .WithObjectSize(filestream.Length)
                    .WithContentType(contentType);

                await _minioClient.PutObjectAsync(putObjectArgs);

                return filename;
            });
        }

        public async Task<string> UploadFileAsync(UploadGeneratedFileDto request)
            => await UploadFileAsync(request, DefaultUploadPolicy);

        public async Task<string> UploadFileAsync(UploadGeneratedFileDto request, FileUploadPolicy policy)
        {
            if (request.Bytes.Length == 0)
                throw new ArgumentException("File bytes are required.", nameof(request));

            FileUploadValidation.EnsureSizeIsAllowed(request.Bytes.LongLength, policy);

            var contentType = FileUploadValidation.ValidateFileNameAndContentType(
                request.FileName,
                request.ContentType,
                policy);

            return await ExecuteMinioAsync("upload generated file", async () =>
            {
                await EnsureBucketExistsAsync();

                var filename = Guid.NewGuid().ToString();
                await using var fileStream = new MemoryStream(request.Bytes);

                var putObjectArgs = new PutObjectArgs()
                    .WithBucket(_bucket)
                    .WithObject(filename)
                    .WithStreamData(fileStream)
                    .WithObjectSize(fileStream.Length)
                    .WithContentType(contentType);

                await _minioClient.PutObjectAsync(putObjectArgs);

                return filename;
            });
        }

        public Task<string> GenerateFileUrl(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                throw new ArgumentException("File token is required.", nameof(token));

            var baseUrl = _publicBaseUrl;
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                var request = HttpContextAccessor.HttpContext?.Request
                    ?? throw new InvalidOperationException("HTTP context is not available.");

                baseUrl = $"{request.Scheme}://{request.Host.Value}".TrimEnd('/');
            }

            return Task.FromResult($"{baseUrl}/api/v1/file/getFile?token={Uri.EscapeDataString(token)}");
        }

        public async Task DeleteFileAsync(string token)
        {
            ValidateFileToken(token);

            await ExecuteMinioAsync("delete file", async () =>
            {
                await EnsureBucketExistsAsync();

                var removeObjectArgs = new RemoveObjectArgs()
                    .WithBucket(_bucket)
                    .WithObject(token);

                await _minioClient.RemoveObjectAsync(removeObjectArgs);
            }, token);
        }

        /// <summary>Anbar hazır olduqdan sonra əlavə yoxlamanı buraxır və ləğv olunan endirməni gözlətmir.</summary>
        private async Task EnsureBucketExistsAsync(CancellationToken cancellationToken = default)
        {
            if (_bucketExists)
                return;

            await _bucketLock.WaitAsync(cancellationToken);
            try
            {
                if (_bucketExists)
                    return;

                if (!await IsBucketExists(_bucket, cancellationToken))
                {
                    var makeBucketArgs = new MakeBucketArgs()
                        .WithBucket(_bucket);

                    try
                    {
                        await _minioClient.MakeBucketAsync(makeBucketArgs, cancellationToken);
                    }
                    catch when (!cancellationToken.IsCancellationRequested)
                    {
                        if (!await IsBucketExists(_bucket, cancellationToken))
                            throw;
                    }
                }

                _bucketExists = true;
            }
            finally
            {
                _bucketLock.Release();
            }
        }

        /// <summary>MinIO anbarının mövcudluğunu sorğunun ləğv siqnalı ilə yoxlayır.</summary>
        private async Task<bool> IsBucketExists(string bucketName, CancellationToken cancellationToken)
        {
            var bucketExistsArgs = new BucketExistsArgs().WithBucket(bucketName);
            bool doesBucketExist = await _minioClient.BucketExistsAsync(bucketExistsArgs, cancellationToken);
            return doesBucketExist;
        }

        private async Task ExecuteMinioAsync(
            string operation,
            Func<Task> action,
            string? token = null)
        {
            await ExecuteMinioAsync(operation, async () =>
            {
                await action();
                return true;
            }, token);
        }

        /// <summary>Storage çağırışını icra edir; provayder xətasını təhlükəsiz biznes cavabına çevirir və xam mətnini loglamır.</summary>
        private async Task<T> ExecuteMinioAsync<T>(
            string operation,
            Func<Task<T>> action,
            string? token = null)
        {
            try
            {
                return await action();
            }
            catch (ObjectNotFoundException exception)
            {
                _logger.LogWarning(
                    ECafe.Shared.Diagnostics.SafeDiagnosticException.ForLogging(exception),
                    "MinIO object was not found during {Operation}. Token: {FileToken}",
                    operation,
                    MaskToken(token));

                throw new NotFoundException(ErrorCode.FileNotFound);
            }
            catch (BucketNotFoundException exception)
            {
                _logger.LogError(
                    ECafe.Shared.Diagnostics.SafeDiagnosticException.ForLogging(exception),
                    "MinIO bucket was not found during {Operation}. Bucket: {BucketName}",
                    operation,
                    _bucket);

                throw new ServiceUnavailableException(ErrorCode.FileStorageUnavailable);
            }
            catch (MinioException exception)
            {
                _logger.LogError(
                    ECafe.Shared.Diagnostics.SafeDiagnosticException.ForLogging(exception),
                    "MinIO failed during {Operation}. Token: {FileToken}",
                    operation,
                    MaskToken(token));

                throw new ServiceUnavailableException(ErrorCode.FileStorageUnavailable);
            }
            catch (Exception exception) when (IsTransientStorageException(exception))
            {
                _logger.LogError(
                    ECafe.Shared.Diagnostics.SafeDiagnosticException.ForLogging(exception),
                    "File storage connection failed during {Operation}. Token: {FileToken}",
                    operation,
                    MaskToken(token));

                throw new ServiceUnavailableException(ErrorCode.FileStorageUnavailable);
            }
        }

        private static bool IsTransientStorageException(Exception exception)
            => exception is HttpRequestException
               or IOException
               or TimeoutException;

        private static void ValidateFileToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token) || !Guid.TryParse(token, out _))
                throw new BadRequestException(ErrorCode.InvalidFileToken);
        }

        private static string MaskToken(string? token)
            => string.IsNullOrWhiteSpace(token) || token.Length <= 8
                ? "***"
                : $"{token[..4]}...{token[^4..]}";

        private static FileUploadPolicy DefaultUploadPolicy => new()
        {
            AllowedExtensions = ".jpg,.jpeg,.png,.webp,.avif,.pdf,.doc,.docx",
            AllowedMimeTypes = "image/jpeg,image/png,image/webp,image/avif,application/pdf,application/msword,application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            MaxSizeMb = 10
        };

    }
}
