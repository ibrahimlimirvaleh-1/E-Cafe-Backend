namespace ECafe.Application.Routes;

public static class ReservationProductOfferRoutes
{
    public const string Context = "api/v1/reservations/{reservationId}/arrival-offer";
    public const string Quotes = Context + "/quotes";
    public const string Consents = Context + "/consents";
    public const string QuoteRequest = Quotes + "/requests/{requestId:guid}";
    public const string ConsentRequest = Consents + "/requests/{requestId:guid}";
    public const string History = Consents + "/history";
    public const string RestaurantContext = "api/v1/restaurants/{restaurantId}/reservations/{reservationId}/arrival-offer";
    public const string RestaurantHistory = RestaurantContext + "/consents/history";
    public const string WaiterContext = "api/v1/restaurants/{restaurantId}/service/reservations/{reservationId}/arrival-offer";
}
