namespace ECafe.Application.Routes;

public static class VisitFeedbackRoutes
{
    public const string Public = "api/v1/public/restaurants/{restaurantId:int}";
    public const string PublicService = Public + "/visit-reviews/service";
    public const string PublicFood = Public + "/items/{itemId:int}/visit-reviews";
    public const string Restaurant = "api/v1/restaurants/{restaurantId:int}";
    public const string Visit = Restaurant + "/visits/{visitId:int}/visit-reviews";
    public const string Reviews = Restaurant + "/visit-reviews";
    public const string Mine = Reviews + "/mine/{reviewId:int}";
    public const string Delete = Mine + "/delete";
    public const string Reactions = Reviews + "/reactions";
    public const string Like = Reviews + "/{reviewId:int}/like";
    public const string Operation = Reviews + "/operations/{requestId:guid}";
    public const string Management = Reviews + "/management";
    public const string Reply = Management + "/{reviewId:int}/reply";
    public const string Report = Management + "/{reviewId:int}/report";
    public const string Admin = "api/v1/platform/visit-reviews";
    public const string AdminTarget = Admin + "/{restaurantId:int}/{targetId:int}";
    public const string AdminReports = AdminTarget + "/reports";
    public const string AdminHistory = AdminTarget + "/history";
    public const string Visibility = AdminTarget + "/visibility";
}
