namespace ECafe.Application.Routes;

public static class ManualSettlementRoutes
{
    public const string Root = Routes.Payment.SessionBill + "/manual-payments";
    public const string ByRequest = Root + "/requests/{requestId:guid}";
}
