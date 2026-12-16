using System.Globalization;

namespace ECafe.Application.Routes;

public static class RestaurantCampaignRoutes
{
    public const string Collection = "api/v1/restaurants/{restaurantId:int}/campaigns";
    public const string Detail = Collection + "/{campaignId:int}";
    public const string ByRequest = Collection + "/by-request/{requestId:guid}";
    public const string Publish = Detail + "/publish";
    public const string Unpublish = Detail + "/unpublish";
    public const string Image = Detail + "/image";
    public const string PublicCollection = "api/v1/public/restaurants/{restaurantId:int}/campaigns";
    public const string PublicImage = PublicCollection + "/{campaignId:int}/image";
    public const string EmailPreference = "api/v1/customers/me/campaign-email-preference";
    public const string EmailUnsubscribe = "api/v1/public/campaign-email/unsubscribe";

    /// <summary>İctimai fayl tokeni vermədən yalnız kampaniyanın cari görünmə qaydasından keçən şəkil yolu yaradır.</summary>
    public static string ImageUrl(int restaurantId, int campaignId, bool isPublic)
        => "/" + (isPublic ? PublicImage : Image)
            .Replace("{restaurantId:int}", restaurantId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{campaignId:int}", campaignId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
