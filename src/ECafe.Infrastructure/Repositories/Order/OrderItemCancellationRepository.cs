using System.Security.Cryptography;
using ECafe.Application.Repositories.Order;
using ECafe.Domain.Entities;
using ECafe.Infrastructure.Context;

namespace ECafe.Infrastructure.Repositories.Order;

public sealed class OrderItemCancellationRepository(ECafeDbContext context) : BaseRepository<OrderItemCancellation>(context), IOrderItemCancellationRepository
{
    /// <summary>Sorğu açarını masa kilidindən əvvəl mənfi advisory sahəsində ardıcıllaşdırır; hash toqquşması yalnız təhlükəsiz gözləmə yaradır.</summary>
    public Task LockRequestAsync(int restaurantId, Guid requestId, CancellationToken cancellationToken)
    {
        var hash = SHA256.HashData(requestId.ToByteArray());
        var key = BitConverter.ToInt32(hash, 0) | int.MinValue;
        return Context.TransactionLocks.LockAdvisoryAsync(restaurantId, key, cancellationToken);
    }
}
