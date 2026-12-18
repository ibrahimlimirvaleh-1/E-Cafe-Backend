namespace ECafe.Application.Routes;

public static class RestaurantReviewRoutes
{
    public const string Public = "api/v1/public/restaurants/{restaurantId:int}/reviews";
    public const string Customer = "api/v1/restaurants/{restaurantId:int}/reviews";
    public const string Manager = "api/v1/restaurants/{restaurantId:int}/reviews/management";
    public const string Admin = "api/v1/platform/restaurant-reviews";
    public const string CustomerMe = Customer + "/me";
    public const string Reactions = Customer + "/reactions";
    public const string ReactionOperation = Reactions + "/operations/{requestId:guid}";
    public const string CustomerOperation = Customer + "/operations/{requestId:guid}";
    public const string CustomerDetail = Customer + "/{reviewId:int}";
    public const string CustomerDelete = CustomerDetail + "/delete";
    public const string Like = CustomerDetail + "/like";
    public const string ManagerOperation = Manager + "/operations/{requestId:guid}";
    public const string Reply = Manager + "/{reviewId:int}/reply";
    public const string DeleteReply = Reply + "/delete";
    public const string Report = Manager + "/{reviewId:int}/report";
    public const string AdminReports = Admin + "/{visitId:int}/reports";
    public const string AdminHistory = Admin + "/{visitId:int}/history";
    public const string AdminOperation = Admin + "/{restaurantId:int}/operations/{requestId:guid}";
    public const string Moderate = Admin + "/{restaurantId:int}/{visitId:int}";
}
