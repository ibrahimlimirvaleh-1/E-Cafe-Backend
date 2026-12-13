namespace ECafe.Application.Routes;

public static class ReservationOrderConversionRoutes
{
    public const string Customer = "api/v1/reservations/{reservationId}/order-conversion";
    public const string Restaurant = "api/v1/restaurants/{restaurantId}/reservations/{reservationId}/order-conversion";
    public const string Waiter = "api/v1/restaurants/{restaurantId}/service/reservations/{reservationId}/order-conversion";
    public const string Request = Waiter + "/requests/{requestId:guid}";
}
