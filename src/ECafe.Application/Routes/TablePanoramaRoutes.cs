namespace ECafe.Application.Routes;

public static class TablePanoramaRoutes
{
    public const string Admin = "api/v1/admin/restaurants/{restaurantId:int}/table-panoramas";
    public const string Manager = "api/v1/manager/restaurants/{restaurantId:int}/table-panoramas";
    public const string Public = "api/v1/restaurants/{restaurantId:int}/table-panoramas";
    public const string Setting = Admin + "/setting";
    public const string Table = Admin + "/{tableId:int}";
    public const string Operation = Admin + "/operations/{requestId:guid}";
    public const string AdminImage = Table + "/{version:int}/image";
    public const string ManagerImage = Manager + "/{tableId:int}/{version:int}/image";
    public const string PublicImage = "api/v1/restaurants/{restaurantId:int}/tables/{tableId:int}/panorama/{version:int}";

    /// <summary>Yalnız məlum auditoriya və yoxlanmış identifikatorlardan nisbi media yolu qurur.</summary>
    public static string ImagePath(string audience, int restaurantId, int tableId, int version)
        => "/" + (audience switch { "admin" => AdminImage, "manager" => ManagerImage, _ => PublicImage })
            .Replace("{restaurantId:int}", restaurantId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{tableId:int}", tableId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{version:int}", version.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
