using ECafe.Application.Repositories.Order;
using ECafe.Domain.Entities;
using ECafe.Domain.Exceptions;
using ECafe.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Repositories.Order;

public sealed class OrderRefundRepository(ECafeDbContext db) : BaseRepository<OrderRefund>(db), IOrderRefundRepository
{
    /// <summary>Soft-delete edilmiş qeydlər daxil olmaqla ilkin ödənişlərin ledgerini sətirləri ilə tracking-siz oxuyur.</summary>
    public Task<List<OrderRefund>> GetLedgerAsync(IReadOnlyCollection<int> paymentIds, CancellationToken token)
        => Query().IgnoreQueryFilters().Include(row => row.Lines)
            .Where(row => paymentIds.Contains(row.SourcePaymentId)).AsNoTracking().ToListAsync(token);

    /// <summary>Restoran üzrə UUID replay qeydini sətirləri ilə izləyir; silinmiş maliyyə tarixçəsini də saxlayır.</summary>
    public Task<OrderRefund?> FindByRequestAsync(int restaurantId, Guid requestId, CancellationToken token)
        => QueryTracked().IgnoreQueryFilters().Include(row => row.Lines)
            .SingleOrDefaultAsync(row => row.RestaurantId == restaurantId && row.RequestId == requestId, token);

    /// <summary>Kilidli nəticə yeniləməsi üçün yalnız marşrutun restoran və sifarişinə aid refundu izləyir.</summary>
    public Task<OrderRefund?> FindForUpdateAsync(int restaurantId, int orderId, int refundId, CancellationToken token)
        => QueryTracked().IgnoreQueryFilters().Include(row => row.Lines)
            .SingleOrDefaultAsync(row => row.Id == refundId && row.OrderId == orderId && row.RestaurantId == restaurantId, token);

    /// <summary>Ikinci transactionun kilidinden sonra evvel izlenen statusu DB-den yenileyir; gecikmis cavab terminal neticeni ezmir.</summary>
    public Task ReloadAsync(OrderRefund refund, CancellationToken token) => Context.Entry(refund).ReloadAsync(token);

    /// <summary>DB-nin təkrar açar və aktiv refund qorumasını biznes konfliktinə çevirir; transaction geri qaytarılır.</summary>
    public async Task SaveRefundChangesAsync()
    {
        try { await SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is System.Data.Common.DbException { SqlState: "23505" } &&
            exception.Entries.Any(entry => entry.Entity is OrderRefund))
        { throw new BusinessRuleException(ErrorCode.OrderRefundKeyConflict); }
    }
}
