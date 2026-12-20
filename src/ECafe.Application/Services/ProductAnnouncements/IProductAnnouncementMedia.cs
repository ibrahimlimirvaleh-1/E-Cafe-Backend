using ECafe.Application.DTOs.File;
using ECafe.Application.DTOs.ProductAnnouncements;

namespace ECafe.Application.Services.ProductAnnouncements;

public interface IProductAnnouncementMedia
{
    Task<AnnouncementImagePolicy?> PolicyAsync(CancellationToken token);
    Task ValidateAttachmentAsync(int fileId, int actor, CancellationToken token);
    Task ValidateExistingAsync(int fileId, CancellationToken token);
    Task<GetFileResponse> ReadAsync(int fileId, CancellationToken token);
}
