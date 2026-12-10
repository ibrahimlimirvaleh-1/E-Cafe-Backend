using ECafe.Application.Repositories.Item;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.Reservation.Concrete;

public sealed class ReservationProductOfferTerms(IItemRepository menu)
{
    /// <summary>Ilkin snapshotu deyismeden cari katalogu tek sorguda oxuyur; mehsul ve kateqoriya soft-delete-i status kimi gosterir.</summary>
    public async Task<ReservationProductOffer> BuildAsync(int restaurantId, ReservationSelectionRevision selection, int[] exclusions, CancellationToken token)
    {
        var ids = selection.Lines.Select(row => row.ItemId).ToArray();
        var products = await menu.Query().IgnoreQueryFilters().Where(row => row.RestaurantId == restaurantId && ids.Contains(row.Id))
            .Include(row => row.Category).ToDictionaryAsync(row => row.Id, token);
        var result = new ReservationProductOffer { SelectionRevisionId = selection.Id, SelectionRevision = selection.Revision };
        foreach (var snapshot in selection.Lines.OrderBy(row => row.ItemId))
        {
            products.TryGetValue(snapshot.ItemId, out var product);
            var onSale = product is { IsDeleted: false, IsActive: true, Category: { IsDeleted: false, IsActive: true } } &&
                product.Category.RestaurantId == restaurantId;
            if (onSale && (string.IsNullOrWhiteSpace(product!.Name) || product.Name.Length > 150 || product.BasePrice < 0 ||
                product.BasePrice > 99999999.99m || decimal.Round(product.BasePrice, 2) != product.BasePrice))
                throw new BusinessRuleException(ErrorCode.ProductOfferUnavailable);
            var available = onSale && product!.IsAvailable &&
                (product.StatusId == StatusIds.Item(ItemStatus.Available) || product.StatusId == StatusIds.Item(ItemStatus.Limited));
            var excluded = exclusions.Contains(snapshot.ItemId);
            result.Lines.Add(new ReservationProductOfferLine { ItemId = snapshot.ItemId, Name = snapshot.Name,
                CurrentName = onSale ? product!.Name : null, Quantity = snapshot.Quantity, Note = snapshot.Note,
                InitialUnitPrice = snapshot.InitialUnitPrice, CurrentUnitPrice = onSale ? product!.BasePrice : null,
                Availability = !onSale ? ReservationProductOfferPolicy.NotOnSale : !available ? ReservationProductOfferPolicy.Unavailable : ReservationProductOfferPolicy.Available,
                ExcludedByCustomer = excluded, Included = available && !excluded,
                CatalogVersion = product is null ? "missing" : ReservationProductOfferPolicy.CatalogVersion(product) });
        }
        result.Total = result.Lines.Where(row => row.Included).Sum(row => row.CurrentUnitPrice!.Value * row.Quantity);
        result.InitialIncludedTotal = result.Lines.Where(row => row.Included).Sum(row => row.InitialUnitPrice * row.Quantity);
        result.TermsHash = ReservationProductOfferPolicy.TermsHash(selection.Revision, result.Lines);
        return result;
    }
}
