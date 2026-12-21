using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    /// <summary>Generic bağlama məxfi mesaj, kampaniya və yenilik şəklini ictimailəşdirə bilməz; yoxlama/yazı eyni transaction-dadır.</summary>
    private int SaveWithCampaignFileProtection(Func<int> save)
    {
        var ids = ChangedFileTypeIds();
        if (ids.Length == 0) return save();
        using var transaction = Database.IsRelational() && Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        foreach (var id in ids)
        {
            if (Database.IsRelational()) Database.ExecuteSqlInterpolated($"SELECT id FROM common.files WHERE id = {id} FOR UPDATE");
            if (RestaurantCampaigns.IgnoreQueryFilters().Any(row => row.ImageFileId == id) ||
                ProductAnnouncements.IgnoreQueryFilters().Any(row => row.ImageFileId == id) ||
                FeedbackEntries.Any(row => row.ImageFileId == id) || TablePanoramas.Any(row => row.FileId == id))
                throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);
        }
        var result = save();
        transaction?.Commit();
        return result;
    }

    /// <summary>Async saxlamada faylları ID sırası ilə kilidləyir; məxfi mesaj/kampaniya/yenilik şəklini eyni sətrə görə qoruyur.</summary>
    private async Task<int> SaveWithCampaignFileProtectionAsync(Func<Task<int>> save, CancellationToken token)
    {
        var ids = ChangedFileTypeIds();
        if (ids.Length == 0) return await save();
        await using var transaction = Database.IsRelational() && Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(token) : null;
        foreach (var id in ids)
        {
            if (Database.IsRelational()) await Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM common.files WHERE id = {id} FOR UPDATE", token);
            if (await RestaurantCampaigns.IgnoreQueryFilters().AnyAsync(row => row.ImageFileId == id, token) ||
                await ProductAnnouncements.IgnoreQueryFilters().AnyAsync(row => row.ImageFileId == id, token) ||
                await FeedbackEntries.AnyAsync(row => row.ImageFileId == id, token) ||
                await TablePanoramas.AnyAsync(row => row.FileId == id, token))
                throw new BusinessRuleException(ErrorCode.FileNotFoundOrAlreadyAttached);
        }
        var result = await save();
        if (transaction is not null) await transaction.CommitAsync(token);
        return result;
    }

    /// <summary>Yalnız mövcud faylın növünün həqiqi dəyişməsini seçir; yeni upload və adi metadata yazılarını əlavə transaction-a salmır.</summary>
    private int[] ChangedFileTypeIds()
        => ChangeTracker.Entries<ECafe.Domain.Entities.File>()
            .Where(entry => entry.State == EntityState.Modified && entry.Property(row => row.FileTypeId).IsModified &&
                entry.Property(row => row.FileTypeId).OriginalValue != entry.Property(row => row.FileTypeId).CurrentValue)
            .Select(entry => entry.Entity.Id).Distinct().OrderBy(id => id).ToArray();
}
