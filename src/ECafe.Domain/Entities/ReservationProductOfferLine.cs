using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities;

public sealed class ReservationProductOfferLine : BaseEntity<int>
{
    public int OfferId { get; set; }
    public ReservationProductOffer Offer { get; set; } = null!;
    public int ItemId { get; set; }
    public string Name { get; set; } = null!;
    public string? CurrentName { get; set; }
    public int Quantity { get; set; }
    public string? Note { get; set; }
    public decimal InitialUnitPrice { get; set; }
    public decimal? CurrentUnitPrice { get; set; }
    public string Availability { get; set; } = null!;
    public bool ExcludedByCustomer { get; set; }
    public bool Included { get; set; }
    public string CatalogVersion { get; set; } = null!;
}
