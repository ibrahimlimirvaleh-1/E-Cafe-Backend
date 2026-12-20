namespace ECafe.Application.Routes;

public static class FeedbackRoutes
{
    public const string Customer = "api/v1/feedback";
    public const string Manager = "api/v1/restaurants/{restaurantId:int}/feedback";
    public const string Support = "api/v1/admin/feedback/support";
    public const string Oversight = "api/v1/admin/feedback/oversight";
    private const string Capabilities = "/capabilities";
    private const string Detail = "/{id:int}";
    private const string Entries = Detail + "/entries";
    private const string Messages = Detail + "/messages";
    private const string Resolve = Detail + "/resolve";
    private const string Reopen = Detail + "/reopen";
    private const string Read = Detail + "/read";
    private const string Image = Entries + "/{entryId:int}/image";
    private const string Operation = "/operations/{requestId:guid}";
    public const string Restaurants = Customer + "/restaurants";
    public const string Records = Customer + "/records";

    public const string CustomerCapabilities = Customer + Capabilities;
    public const string CustomerDetail = Customer + Detail;
    public const string CustomerEntries = Customer + Entries;
    public const string CustomerImage = Customer + Image;
    public const string CustomerOperation = Customer + Operation;
    public const string CustomerMessages = Customer + Messages;
    public const string CustomerRead = Customer + Read;
    public const string CustomerReopen = Customer + Reopen;

    public const string ManagerCapabilities = Manager + Capabilities;
    public const string ManagerDetail = Manager + Detail;
    public const string ManagerEntries = Manager + Entries;
    public const string ManagerImage = Manager + Image;
    public const string ManagerOperation = Manager + Operation;
    public const string ManagerMessages = Manager + Messages;
    public const string ManagerRead = Manager + Read;
    public const string ManagerResolve = Manager + Resolve;

    public const string SupportCapabilities = Support + Capabilities;
    public const string SupportDetail = Support + Detail;
    public const string SupportEntries = Support + Entries;
    public const string SupportImage = Support + Image;
    public const string SupportOperation = Support + Operation;
    public const string SupportMessages = Support + Messages;
    public const string SupportRead = Support + Read;
    public const string SupportResolve = Support + Resolve;

    public const string OversightCapabilities = Oversight + Capabilities;
    public const string OversightDetail = Oversight + Detail;
    public const string OversightEntries = Oversight + Entries;
    public const string OversightImage = Oversight + Image;
}
