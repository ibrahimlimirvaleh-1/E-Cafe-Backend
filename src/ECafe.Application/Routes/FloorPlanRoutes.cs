namespace ECafe.Application.Routes;

public static class FloorPlanRoutes
{
    public const string Public = "api/v1/public/restaurants/{restaurantId:int}/floor-plan";
    public const string Manager = "api/v1/restaurants/{restaurantId:int}/floor-plan";
    public const string Admin = "api/v1/admin/restaurants/{restaurantId:int}/floor-plan";
    public const string PublicImage = Public + "/image/{version:int}";
    public const string ManagerImage = Manager + "/image/{version:int}";
    public const string ManagerReplace = Manager + "/image";
    public const string ManagerPoints = Manager + "/points";
    public const string AdminSetting = Admin + "/setting";
    public const string AdminOperation = Admin + "/operations/{requestId:guid}";
    public const string ManagerOperation = Manager + "/operations/{requestId:guid}";

    /// <summary>Fayl tokeni əvəzinə yalnız versiyaya bağlı API ünvanını qaytarır.</summary>
    public static string ImagePath(bool manager, int restaurantId, int version)
        => "/" + (manager ? ManagerImage : PublicImage)
            .Replace("{restaurantId:int}", restaurantId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{version:int}", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
