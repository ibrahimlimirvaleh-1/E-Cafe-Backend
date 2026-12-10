using ECafe.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext
{
    /// <summary>B tarixçəsi dəyişmir; yeni sətirlər yalnız eyni SaveChanges-də yaradılan təklifə aiddir; saxlanmış/razılaşdırılmış təklifin tarixçəsinə sonradan əlavə edilmir.</summary>
    private void EnsureImmutableProductOfferHistory()
    {
        foreach (var entry in ChangeTracker.Entries())
            if (entry.Entity is ReservationProductOffer or ReservationProductOfferLine or ReservationProductConsent &&
                entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Product offer and consent history is immutable.");
        var addedOffers = ChangeTracker.Entries<ReservationProductOffer>()
            .Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity).ToHashSet();
        foreach (var entry in ChangeTracker.Entries<ReservationProductOfferLine>())
            if (entry.State == EntityState.Added && !addedOffers.Contains(entry.Entity.Offer))
                throw new InvalidOperationException("Persisted product offer lines are immutable.");
    }
}
