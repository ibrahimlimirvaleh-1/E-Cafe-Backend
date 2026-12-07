namespace ECafe.Application.Routes;

public static class OrderRefundRoutes
{
    public const string Context = "api/v1" + "/restaurants/{restaurantId}/orders/{orderId}/refunds";
    public const string Quote = Context + "/quote";
    public const string Detail = Context + "/{refundId:int}";
    public const string ByRequest = Context + "/by-request/{requestId:guid}";
    public const string Refresh = Detail + "/refresh";
    public const string Simulate = Detail + "/simulate";
}
