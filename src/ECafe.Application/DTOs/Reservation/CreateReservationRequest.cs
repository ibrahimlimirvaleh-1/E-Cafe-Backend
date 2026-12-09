namespace ECafe.Application.DTOs.Reservation
{
    [System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
    public class CreateReservationRequest
    {
        public int TableId {  get; set; }

        public DateTimeOffset ReservedAt { get; set; }

        public int PeopleCount { get; set; }

        public string? Note { get; set; }

        public bool AcceptsLimitedSeating { get; set; }

        public decimal? ExpectedDepositAmount { get; set; }

        public IReadOnlyList<ReservationPreselectionItemRequest>? PreselectionItems { get; set; }
        public Guid? PreselectionRequestId { get; set; }

    }
}
