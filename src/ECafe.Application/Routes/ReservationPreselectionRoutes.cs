namespace ECafe.Application.Routes;

public static class ReservationPreselectionRoutes
{
    public const string Setting = "api/v1/restaurants/{restaurantId}/reservation-preselection";
    public const string Public = "api/v1/public/restaurants/{restaurantId}/reservation-preselection";
    public const string Selection = "api/v1/reservations/{reservationId}/preselection";
    public const string History = Selection + "/history";
    public const string Request = Selection + "/requests/{requestId:guid}";
    public const string CreationRequest = "api/v1/restaurants/{restaurantId}/reservations/preselection-requests/{requestId:guid}";
    public const string RestaurantSelection = "api/v1/restaurants/{restaurantId}/reservations/{reservationId}/preselection";
    public const string RestaurantHistory = RestaurantSelection + "/history";
}
