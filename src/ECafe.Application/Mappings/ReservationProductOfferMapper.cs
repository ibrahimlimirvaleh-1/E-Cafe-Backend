using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Domain.Entities;

namespace ECafe.Application.Mappings;

public static class ReservationProductOfferMapper
{
    /// <summary>Exact teklif snapshotunu cari etibarliliqdan ayri gosterir; excluded setirler cem yaratmir.</summary>
    public static ReservationProductOfferResponse Offer(ReservationProductOffer row, bool current)
        => new(row.Id, row.Revision, row.SelectionRevision, row.CreatedAt, current,
            row.Lines.OrderBy(line => line.ItemId).Select(line => new ReservationProductOfferLineResponse(line.ItemId, line.Name,
                line.CurrentName, line.Quantity, line.Note, line.InitialUnitPrice, line.CurrentUnitPrice, line.Availability,
                line.ExcludedByCustomer, line.Included, line.Included ? line.CurrentUnitPrice!.Value * line.Quantity : null)).ToArray(),
            row.Total, row.InitialIncludedTotal, row.Total - row.InitialIncludedTotal);

    /// <summary>Yalniz qebul olunan immutable setirleri qaytarir; bu cavab Order veya bank tesdiqi deyil.</summary>
    public static ReservationProductConsentResponse Consent(ReservationProductConsent row)
        => Consent(row, row.Offer);

    /// <summary>Yeni saved entity-nin tracking graph-ini deyismeden ayrica immutable teklifden receipt qurur.</summary>
    public static ReservationProductConsentResponse Consent(ReservationProductConsent row, ReservationProductOffer offer)
        => new(row.Id, row.RequestId, row.OfferId, offer.Revision, offer.SelectionRevision, row.AcceptedAt,
            row.ActorUserId, offer.Total, offer.Lines.Where(line => line.Included).OrderBy(line => line.ItemId)
                .Select(line => new ReservationProductConsentLineResponse(line.ItemId, line.CurrentName!, line.Quantity,
                    line.Note, line.CurrentUnitPrice!.Value, line.CurrentUnitPrice.Value * line.Quantity)).ToArray());
}
