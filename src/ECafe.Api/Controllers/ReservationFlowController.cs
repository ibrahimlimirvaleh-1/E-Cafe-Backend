using ECafe.Application.DTOs.Reservation;
using ECafe.Api.Security;
using ECafe.Application.Features.Commands.Reservation.ApprovePaymentProof;
using ECafe.Application.Features.Commands.Reservation.Cancel;
using ECafe.Application.Features.Commands.Reservation.CancelRestaurantReservation;
using ECafe.Application.Features.Commands.Reservation.CheckIn;
using ECafe.Application.Features.Commands.Reservation.MarkArrival;
using ECafe.Application.Features.Commands.Reservation.Reception;
using ECafe.Application.Features.Commands.Reservation.Complete;
using ECafe.Application.Features.Commands.Reservation.RejectPaymentProof;
using ECafe.Application.Features.Commands.Reservation.SendPaymentInstruction;
using ECafe.Application.Features.Commands.Reservation.SubmitPaymentProof;
using ECafe.Application.Features.Commands.Reservation.WaiveDeposit;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers;

[Authorize]
public sealed class ReservationFlowController : BaseController
{
    [RequireRole(RoleCode.Customer)]
    [HttpPost(ApiRoutes.ReservationFlow.SubmitPaymentProof)]
    [RetiredManualPayment]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SubmitPaymentProof(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        [FromForm] SubmitPaymentProofCommand request,
        CancellationToken cancellationToken)
    {
        request.RestaurantId = restaurantId;
        request.ReservationId = reservationId;

        var result = await Mediator.Send(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    [RequireRole(RoleCode.Customer)]
    [HttpPost(ApiRoutes.ReservationFlow.Cancel)]
    public async Task<IActionResult> Cancel(
        [FromRoute] int reservationId,
        [FromBody] ReservationCancellationRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new CancelReservationCommand
        {
            ReservationId = reservationId,
            Reason = request?.Reason
        }, cancellationToken);

        return Ok(result);
    }

    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.WaiveDeposit)]
    public async Task<IActionResult> WaiveDeposit(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        [FromBody] ReservationCancellationRequest request,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new WaiveDepositCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId,
            Reason = request?.Reason ?? string.Empty
        }, cancellationToken);

        return Ok(result);
    }

    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.SendPaymentInstruction)]
    [RetiredManualPayment]
    public async Task<IActionResult> SendPaymentInstruction(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        [FromBody] SendPaymentInstructionCommand request,
        CancellationToken cancellationToken)
    {
        request.RestaurantId = restaurantId;
        request.ReservationId = reservationId;

        var result = await Mediator.Send(request, cancellationToken);
        return Ok(result);
    }

    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.ApprovePaymentProof)]
    [RetiredManualPayment]
    public async Task<IActionResult> ApprovePaymentProof(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new ApprovePaymentProofCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId
        }, cancellationToken);

        return Ok(result);
    }

    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.RejectPaymentProof)]
    [RetiredManualPayment]
    public async Task<IActionResult> RejectPaymentProof(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        [FromBody] ReservationCancellationRequest request,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new RejectPaymentProofCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId,
            Reason = request?.Reason ?? string.Empty
        }, cancellationToken);

        return Ok(result);
    }

    [HasPermission(PermissionCode.RecordReservationArrival)]
    [HttpPost(ApiRoutes.ReservationFlow.MarkArrived)]
    public async Task<IActionResult> MarkArrived(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new MarkReservationArrivalCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId
        }, cancellationToken);

        return Ok(result);
    }

    /// <summary>Menecer və ya sahibkar gəlmiş, amma əyləşməmiş qonağın ayrılmasını səbəbi ilə qeyd edir.</summary>
    /// <remarks>ReasonCode: 1 = restoran masa təmin edə bilmədi, 2 = müştəri özü ayrıldı. Reason məcburidir. Restoran səbəbli ayrılma restoran ləğvi, digər hal mövcud müştəri refund qaydasına uyğun hesablanır.</remarks>
    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.RecordDeparture)]
    public async Task<IActionResult> RecordDeparture([FromRoute] int restaurantId, [FromRoute] int reservationId,
        [FromBody] ReservationDepartureRequest request, CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new RecordReservationDepartureCommand(restaurantId, reservationId, request), cancellationToken));

    /// <summary>Menecer və ya sahibkar gözləyən qonağın masasını razılığı ilə dəyişir.</summary>
    /// <remarks>CustomerConsent true olmalıdır. Yeni masa eyni restorana aid, aktiv, tutum və vaxt baxımından uyğun olmalıdır. Depozit, rezervasiya, çıxış və refund şərtləri dəyişmir; masa sessiyası açılmır.</remarks>
    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.ChangeTable)]
    public async Task<IActionResult> ChangeTable([FromRoute] int restaurantId, [FromRoute] int reservationId,
        [FromBody] ReservationTableChangeRequest request, CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new ChangeReservationTableCommand(restaurantId, reservationId, request), cancellationToken));

    [HasPermission(PermissionCode.SeatReservationGuest)]
    [HttpPost(ApiRoutes.ReservationFlow.CheckIn)]
    public async Task<IActionResult> CheckIn(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new CheckInReservationCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId
        }, cancellationToken);

        return Ok(result);
    }

    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.Complete)]
    public async Task<IActionResult> Complete(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new CompleteReservationCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId
        }, cancellationToken);

        return Ok(result);
    }

    /// <summary>Ofisiant özünə təyin olunmuş rezervasiyanın masa xidmətini tamamlayır.</summary>
    /// <remarks>Aktiv rol və sessiyanın ofisianta aid olması DB-dən yoxlanılır. Müştəri ayrıldıqdan sonra çağırın. Tarix keçdiyi üçün avtomatik işləmir; sifariş, ödəniş və refund dəyişmir. Eyni uğurlu bağlama təkrarı ikinci tarixçə/bildiriş yaratmır.</remarks>
    [HasPermission(PermissionCode.SeatReservationGuest)]
    [HttpPost(ApiRoutes.TableSessionFlow.CompleteOwnReservation)]
    [ProducesResponseType(typeof(ReservationActionResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> CompleteOwnService([FromRoute] int restaurantId, [FromRoute] int reservationId, CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new CompleteOwnReservationCommand(restaurantId, reservationId), cancellationToken));

    [HasPermission(PermissionCode.ManageReservations)]
    [HttpPost(ApiRoutes.ReservationFlow.CancelForRestaurant)]
    public async Task<IActionResult> CancelForRestaurant(
        [FromRoute] int restaurantId,
        [FromRoute] int reservationId,
        [FromBody] ReservationCancellationRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await Mediator.Send(new CancelRestaurantReservationCommand
        {
            RestaurantId = restaurantId,
            ReservationId = reservationId,
            Reason = request?.Reason
        }, cancellationToken);

        return Ok(result);
    }
}
