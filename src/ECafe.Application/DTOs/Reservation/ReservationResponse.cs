namespace ECafe.Application.DTOs.Reservation;

public sealed class ReservationResponse
{
    public int Id { get; init; }
    public int RestaurantId { get; init; }
    public long? PreselectionRevision { get; init; }
    public Guid? PreselectionRequestId { get; init; }
    public int TableId { get; init; }
    public DateTimeOffset ReservedAt { get; init; }
    public DateTimeOffset? ReservationArrivalCutoffAt { get; init; }
    public string? TimeZone { get; init; }
    public DateTimeOffset NoShowDeadlineAt { get; init; }
    public DateTimeOffset? ArrivedAt { get; init; }
    public DateTimeOffset? SeatedAt { get; init; }
    public ReservationWaitingInfo? Waiting { get; init; }
    public bool RequiresReceptionReview { get; init; }
    public int? TableSessionId { get; init; }
    public bool RequiresSessionCloseReview { get; init; }
    public DateTimeOffset? SessionCloseReviewDueAt { get; init; }
    public DateTimeOffset? SessionCloseReviewConfirmedAt { get; init; }
    public bool CanCompleteSession { get; init; }
    public ECafe.Domain.Enums.ReservationDepartureReason? DepartureReason { get; init; }
    public DateTimeOffset? MustVacateAt { get; init; }
    public int PeopleCount { get; init; }
    public int StatusId { get; init; }
    public string Status { get; init; } = null!;
    public string WorkflowFlowCode { get; init; } = null!;
    public decimal DepositAmount { get; init; }
    public bool IsRefundEligible { get; init; }
    public ReservationRefundRequestInfo? RefundRequest { get; init; }
    public DateTimeOffset? HoldExpiresAt { get; init; }
    public DateTimeOffset? RestaurantResponseExpiresAt { get; init; }
    public DateTimeOffset? CancellationDeadline { get; init; }
    public DateTimeOffset? RefundCancellationDeadlineAt { get; init; }
    public bool HasConfirmedDeposit { get; init; }
    public bool CanCancelWithRefund { get; init; }
    public DateTimeOffset? ExpectedArrivalAt { get; init; }
    public DateTimeOffset? ArrivalDecisionExpiresAt { get; init; }
    public string? RestaurantName { get; init; }
    public string? TableName { get; init; }
    public string? CustomerName { get; init; }
    public PaymentInstructionResponse? LatestPaymentInstruction { get; init; }
    public PaymentProofResponse? LatestPaymentProof { get; init; }
    public ReservationRefundResponse? Refund { get; init; }
}
