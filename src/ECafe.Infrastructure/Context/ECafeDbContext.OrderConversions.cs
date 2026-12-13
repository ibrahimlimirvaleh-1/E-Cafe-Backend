using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    /// <summary>Rezervasiyanın ömürlük conversion əlaqəsini bütün save overload-larında dəyişmə və silinmədən qoruyur; ləğv ikinci sifariş yaratmaq qapısını açmır.</summary>
    private void EnsureImmutableOrderConversionHistory()
    {
        foreach (var entry in ChangeTracker.Entries<ReservationOrderConversion>())
            if (entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Reservation order conversion history is immutable.");
    }
}
