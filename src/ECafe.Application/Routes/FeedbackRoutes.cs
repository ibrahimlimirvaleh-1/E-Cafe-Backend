namespace ECafe.Application.Routes;

public static class FeedbackRoutes
{
    public const string Customer = "api/v1/feedback";
    public const string Manager = "api/v1/restaurants/{restaurantId:int}/feedback";
    public const string Support = "api/v1/admin/feedback/support";
    public const string Oversight = "api/v1/admin/feedback/oversight";
    public const string Capabilities = "/capabilities";
    public const string Detail = "/{id:int}";
    public const string Entries = Detail + "/entries";
    public const string Messages = Detail + "/messages";
    public const string Resolve = Detail + "/resolve";
    public const string Reopen = Detail + "/reopen";
    public const string Read = Detail + "/read";
    public const string Image = Entries + "/{entryId:int}/image";
    public const string Operation = "/operations/{requestId:guid}";
    public const string Restaurants = Customer + "/restaurants";
    public const string Records = Customer + "/records";
}
