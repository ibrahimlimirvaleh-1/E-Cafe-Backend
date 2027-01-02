using ECafe.Application.Repositories.File;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.File
{
    public class FileRepository : BaseRepository<Domain.Entities.File>, IFileRepository
    {
        private readonly ECafeDbContext _context;

        public FileRepository(ECafeDbContext context) : base(context)
        {
            _context = context;
        }

        /// <summary>Kampaniya bağlaması, əl ilə silmə və cleanup-u eyni fayl sətrinin transaction kilidi ilə ardıcıllaşdırır.</summary>
        public Task AcquireWriteLockAsync(int fileId, CancellationToken token = default)
            => _context.Database.IsRelational()
                ? _context.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM common.files WHERE id = {fileId} FOR UPDATE", token)
                : Task.CompletedTask;

        public Task<Domain.Entities.File?> GetAttachableByIdAsync(int fileId)
            => AttachableQuery()
                .FirstOrDefaultAsync(file => file.Id == fileId);

        public Task<List<Domain.Entities.File>> GetAttachableByIdsAsync(IEnumerable<int> fileIds)
        {
            var ids = fileIds.Distinct().ToList();
            return AttachableQuery()
                .Where(file => ids.Contains(file.Id))
                .ToListAsync();
        }

        public Task<Domain.Entities.File?> GetWithUsageByIdAsync(int fileId)
            => UsageByIdQuery().FirstOrDefaultAsync(file => file.Id == fileId);

        /// <summary>Fayl endirildikdən sonra aidiyyətləri əvvəlki izlənmiş nüsxədən deyil, cari bazadan oxuyur.</summary>
        public Task<Domain.Entities.File?> GetCurrentDownloadUsageAsync(int fileId, CancellationToken token)
            => UsageByIdQuery().AsNoTracking().FirstOrDefaultAsync(file => file.Id == fileId, token);

        /// <summary>Hər iki fayl oxunuşunda giriş siyasətinin ehtiyac duyduğu aidiyyətləri yükləyir.</summary>
        private IQueryable<Domain.Entities.File> UsageByIdQuery()
            => _context.Files
                .Include(file => file.TablePanoramas)
                .Include(file => file.FeedbackEntries)
                .Include(file => file.ProductAnnouncements)
                .Include(file => file.RestaurantCampaigns)
                .Include(file => file.FileType)
                .Include(file => file.Items)
                .Include(file => file.User)
                .Include(file => file.Restaurant)
                .Include(file => file.RestaurantContracts)
                .Include(file => file.ReservationPaymentProofs)
                    .ThenInclude(proof => proof.Reservation)
                .Include(file => file.ReservationRefundTransferProofs)
                    .ThenInclude(transfer => transfer.ReservationRefund)
                        .ThenInclude(refund => refund.Reservation);

        public Task<Domain.Entities.File?> GetWithUsageByTokenAsync(string token)
            => _context.Files
                .Include(file => file.TablePanoramas)
                .Include(file => file.FeedbackEntries)
                .Include(file => file.ProductAnnouncements)
                .Include(file => file.RestaurantCampaigns)
                .Include(file => file.FileType)
                .Include(file => file.Items)
                .Include(file => file.User)
                .Include(file => file.Restaurant)
                .Include(file => file.RestaurantContracts)
                .Include(file => file.ReservationRefundTransferProofs)
                    .ThenInclude(transfer => transfer.ReservationRefund)
                        .ThenInclude(refund => refund.Reservation)
                .FirstOrDefaultAsync(file => file.Token == token);

        public Task<Domain.Entities.File?> GetPublicByTokenAsync(string token)
            => _context.Files
                .Where(file => file.FileTypeId != (int)ECafe.Domain.Enums.FileTypeCode.TablePanorama &&
                    !file.TablePanoramas.Any() && !file.ProductAnnouncements.Any() && !file.FeedbackEntries.Any())
                .Include(file => file.FileType)
                .FirstOrDefaultAsync(file => file.Token == token);

        public Task<bool> IsAttachedAsync(int fileId)
            => _context.Files
                .AnyAsync(file =>
                    file.Id == fileId &&
                    (file.TablePanoramas.Any() || file.FeedbackEntries.Any() || file.ProductAnnouncements.Any() || file.RestaurantCampaigns.Any() || file.Items.Any() ||
                     file.User != null ||
                     file.RestaurantContracts.Any() ||
                     file.ReservationPaymentProofs.Any() ||
                     file.ReservationRefundTransferProofs.Any() ||
                     EF.Property<int?>(file, "RestaurantId") != null));

        public Task<List<Domain.Entities.File>> GetUnattachedOlderThanAsync(DateTime cutoffUtc, int take)
            => AttachableQuery()
                .Where(file => file.CreatedAt < cutoffUtc)
                .OrderBy(file => file.CreatedAt)
                .Take(take)
                .ToListAsync();

        /// <summary>Məxfi mesaj, yenilik və kampaniya şəklini yenidən bağlama və sahibsiz fayl təmizlənməsindən çıxarır.</summary>
        private IQueryable<Domain.Entities.File> AttachableQuery()
            => _context.Files
                .Where(file =>
                    !file.TablePanoramas.Any() && !file.FeedbackEntries.Any() && !file.ProductAnnouncements.Any() && !file.RestaurantCampaigns.Any() && !file.Items.Any() &&
                    file.User == null &&
                    !file.RestaurantContracts.Any() &&
                    !file.ReservationPaymentProofs.Any() &&
                    !file.ReservationRefundTransferProofs.Any() &&
                    EF.Property<int?>(file, "RestaurantId") == null);
    }
}
