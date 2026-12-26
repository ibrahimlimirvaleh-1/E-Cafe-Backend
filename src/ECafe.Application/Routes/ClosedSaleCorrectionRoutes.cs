namespace ECafe.Application.Routes;

public static class ClosedSaleCorrectionRoutes
{
    public const string Context = "api/v1/restaurants/{restaurantId:int}/orders/{orderId:int}/closed-sale-corrections";
    public const string ByRequest = Context + "/by-request/{requestId:guid}";
}
