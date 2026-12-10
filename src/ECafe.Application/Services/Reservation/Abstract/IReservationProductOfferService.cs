using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Shared.DTOs;

namespace ECafe.Application.Services.Reservation.Abstract;

public interface IReservationProductOfferService
{
    Task<ReservationProductOfferContext> GetAsync(int reservationId, int? restaurantId, ReservationOfferAudience audience, CancellationToken token);
    Task<ReservationProductQuoteReceipt> QuoteAsync(int reservationId, CreateReservationProductQuoteRequest request, CancellationToken token);
    Task<ReservationProductConsentReceipt> AcceptAsync(int reservationId, AcceptReservationProductOfferRequest request, CancellationToken token);
    Task<ReservationProductQuoteReceipt> QuoteRequestAsync(int reservationId, Guid requestId, CancellationToken token);
    Task<ReservationProductConsentReceipt> ConsentRequestAsync(int reservationId, Guid requestId, CancellationToken token);
    Task<PaginatedList<ReservationProductConsentHistoryResponse>> HistoryAsync(int reservationId, int? restaurantId,
        ReservationOfferAudience audience, int pageIndex, int pageSize, CancellationToken token);
}
