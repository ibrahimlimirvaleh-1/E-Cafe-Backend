namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaUploadPolicy(int FileTypeId, long MaxBytes, IReadOnlyList<string> Extensions, IReadOnlyList<string> MimeTypes, int MaxDimension, long MaxPixels, string Projection);
