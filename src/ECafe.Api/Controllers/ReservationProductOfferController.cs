using ECafe.Infrastructure.Authorization;
using ECafe.Domain.Enums;
using ECafe.Application.DTOs.Reservation.ArrivalOffer;
using ECafe.Application.Routes;
using ECafe.Application.Services.Reservation.Abstract;
using Microsoft.AspNetCore.Mvc;

namespace ECafe.Api.Controllers;

[RequireRole(RoleCode.Customer)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReservationProductOfferController(IReservationProductOfferService service) : BaseController
{
    [HttpGet(ReservationProductOfferRoutes.Context)]
    public async Task<IActionResult> Get(int reservationId, CancellationToken token)
        => Ok(await service.GetAsync(reservationId, null, ReservationOfferAudience.Customer, token));

    [HttpPost(ReservationProductOfferRoutes.Quotes)]
    public async Task<IActionResult> Quote(int reservationId, [FromBody] CreateReservationProductQuoteRequest body, CancellationToken token)
        => Ok(await service.QuoteAsync(reservationId, body, token));

    [HttpPost(ReservationProductOfferRoutes.Consents)]
    public async Task<IActionResult> Accept(int reservationId, [FromBody] AcceptReservationProductOfferRequest body, CancellationToken token)
        => Ok(await service.AcceptAsync(reservationId, body, token));

    [HttpGet(ReservationProductOfferRoutes.QuoteRequest)]
    public async Task<IActionResult> QuoteRequest(int reservationId, Guid requestId, CancellationToken token)
        => Ok(await service.QuoteRequestAsync(reservationId, requestId, token));

    [HttpGet(ReservationProductOfferRoutes.ConsentRequest)]
    public async Task<IActionResult> ConsentRequest(int reservationId, Guid requestId, CancellationToken token)
        => Ok(await service.ConsentRequestAsync(reservationId, requestId, token));

    [HttpGet(ReservationProductOfferRoutes.History)]
    public async Task<IActionResult> History(int reservationId, CancellationToken token, int pageIndex = 1, int pageSize = 20)
        => Ok(await service.HistoryAsync(reservationId, null, ReservationOfferAudience.Customer, pageIndex, pageSize, token));
}
