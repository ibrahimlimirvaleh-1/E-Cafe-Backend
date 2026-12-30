namespace ECafe.Application.Routes;

public static class PackageRoutes
{
    public const string Admin = "api/v1/admin/packages";
    public const string Public = "api/v1/public/packages";
    public const string Detail = Admin + "/{id:int}";
    public const string Metadata = Detail + "/metadata";
    public const string Draft = Detail + "/draft";
    public const string Publish = Detail + "/publish";
    public const string Archive = Detail + "/archive";
}
