using System.Reflection;
using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Routes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Tests;

public class ControllerRouteTests
{
    [Fact]
    public void Reorganization_preserves_existing_http_endpoint_contracts()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "ControllerRoutes.contract.json");
        var expected = JsonSerializer.Deserialize<EndpointContract[]>(File.ReadAllText(fixturePath));

        Assert.NotNull(expected);
        // Controller ownership may change; the original verb and URL fixture stays unchanged.
        var actual = SortHttpContracts(GetEndpoints());
        Assert.All(SortHttpContracts(expected), endpoint => Assert.Contains(endpoint, actual));
    }

    [Fact]
    public void Every_controller_endpoint_exists_in_the_central_route_catalog()
    {
        var templates = GetCatalogTemplates();

        Assert.NotEmpty(templates);
        Assert.All(GetEndpoints(), endpoint => Assert.Contains(endpoint.Template, templates));
    }

    [Theory]
    [InlineData(nameof(CustomerFeedbackController), "api/v1/feedback")]
    [InlineData(nameof(ManagerFeedbackController), "api/v1/restaurants/{restaurantId:int}/feedback")]
    [InlineData(nameof(SupportFeedbackController), "api/v1/admin/feedback/support")]
    [InlineData(nameof(FeedbackOversightController), "api/v1/admin/feedback/oversight")]
    public void Feedback_http_contracts_preserve_urls_methods_and_catalog_coverage(string controller, string root)
    {
        var expected = new List<(string Action, string Verb, string Path)>
        {
            ("Capabilities", "GET", root + "/capabilities"),
            ("List", "GET", root),
            ("Detail", "GET", root + "/{id:int}"),
            ("Entries", "GET", root + "/{id:int}/entries"),
            ("Image", "GET", root + "/{id:int}/entries/{entryId:int}/image")
        };
        if (controller != nameof(FeedbackOversightController))
        {
            expected.Add(("Operation", "GET", root + "/operations/{requestId:guid}"));
            expected.Add(("Message", "POST", root + "/{id:int}/messages"));
            expected.Add(("Read", "POST", root + "/{id:int}/read"));
            if (controller == nameof(CustomerFeedbackController))
            {
                expected.Add(("Create", "POST", root));
                expected.Add(("Reopen", "POST", root + "/{id:int}/reopen"));
                expected.Add(("Restaurants", "GET", root + "/restaurants"));
                expected.Add(("Records", "GET", root + "/records"));
            }
            else expected.Add(("Resolve", "POST", root + "/{id:int}/resolve"));
        }
        var actual = GetEndpoints().Where(endpoint => endpoint.Controller == controller).ToArray();
        Assert.Equal(expected.OrderBy(endpoint => endpoint.Action), actual.Select(endpoint =>
            (endpoint.Action, endpoint.HttpMethod, endpoint.Template)).OrderBy(endpoint => endpoint.Action));
        var templates = GetCatalogTemplates();
        Assert.All(actual, endpoint => Assert.Contains(endpoint.Template, templates));
    }

    [Fact]
    public void Feedback_catalog_exposes_complete_paths_not_shared_suffixes()
    {
        var templates = typeof(FeedbackRoutes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!).ToArray();
        Assert.NotEmpty(templates);
        Assert.All(templates, template => Assert.StartsWith("api/v1/", template));
    }

    [Fact]
    public void Catalog_discovers_standalone_and_nested_route_groups_without_duplicates()
    {
        var groups = GetCatalogGroups().ToArray();

        Assert.Contains(typeof(ApiRoutes), groups);
        Assert.Contains(typeof(ApiRoutes.TableSession), groups);
        Assert.Contains(typeof(OrderRefundRoutes), groups);
        Assert.Equal(groups.Length, groups.Distinct().Count());
    }

    [Fact]
    public void Refund_controller_routes_remain_part_of_the_catalog_contract()
    {
        var templates = GetCatalogTemplates();
        var endpoints = GetEndpoints().Where(endpoint => endpoint.Controller == nameof(OrderRefundController)).ToArray();

        Assert.Equal(7, endpoints.Length);
        Assert.All(endpoints, endpoint => Assert.Contains(endpoint.Template, templates));
    }

    [Fact]
    public void Catalog_does_not_register_private_route_prefixes_as_endpoints()
    {
        var prefix = typeof(ApiRoutes).GetField("Base", BindingFlags.NonPublic | BindingFlags.Static)!
            .GetRawConstantValue();

        Assert.DoesNotContain(Assert.IsType<string>(prefix), GetCatalogTemplates());
    }

    private static IEnumerable<EndpointContract> GetEndpoints()
        => typeof(BaseController).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(BaseController)))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>()
                    .SelectMany(attribute => attribute.HttpMethods.Select(verb => new EndpointContract(
                        type.Name, method.Name, verb, attribute.Template ?? string.Empty)))));

    [Fact]
    public void Every_http_route_has_one_controller_action()
    {
        var endpoints = GetEndpoints().ToArray();
        Assert.Equal(endpoints.Length, endpoints.Select(e => (e.HttpMethod, e.Template)).Distinct().Count());
    }

    [Theory]
    [InlineData(nameof(RestaurantReservationController.GetService))]
    [InlineData(nameof(RestaurantReservationController.GetList))]
    public void Restaurant_reservation_lists_bind_restaurant_id_only_from_route(string actionName)
    {
        var method = typeof(RestaurantReservationController).GetMethod(actionName)!;
        var parameters = method.GetParameters();

        Assert.Single(parameters, parameter => parameter.GetCustomAttribute<FromRouteAttribute>() is not null);
        var query = Assert.Single(parameters, parameter => parameter.GetCustomAttribute<FromQueryAttribute>() is not null);
        Assert.Equal(typeof(RestaurantReservationsQueryRequest), query.ParameterType);
        Assert.Null(query.ParameterType.GetProperty("RestaurantId"));
    }

    private static HttpEndpointContract[] SortHttpContracts(IEnumerable<EndpointContract> endpoints)
        => endpoints.Select(endpoint => new HttpEndpointContract(endpoint.HttpMethod, endpoint.Template))
            .OrderBy(endpoint => endpoint.HttpMethod, StringComparer.Ordinal)
            .ThenBy(endpoint => endpoint.Template, StringComparer.Ordinal)
            .ToArray();

    /// <summary>Yalniz merkezi route namespace-indeki public statik qruplari tapir; controller atributlarindan kataloq yaratmir.</summary>
    private static IEnumerable<Type> GetCatalogGroups()
        => typeof(ApiRoutes).Assembly.GetTypes()
            .Where(type => type.Namespace == typeof(ApiRoutes).Namespace && type.IsPublic && type.IsAbstract && type.IsSealed)
            .SelectMany(GetRouteGroups);

    /// <summary>Ayrica ve daxili qruplarin yalniz public string sabitlerini toplayir; gizli prefix ve controller istisnasi daxil etmir.</summary>
    private static HashSet<string> GetCatalogTemplates()
        => GetCatalogGroups()
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Movcud daxili route qruplarini rekursiv saxlayir; public nested tip kok qrup kimi ikinci defe daxil edilmir.</summary>
    private static IEnumerable<Type> GetRouteGroups(Type type)
    {
        yield return type;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public))
        foreach (var group in GetRouteGroups(nested))
            yield return group;
    }

    public sealed record EndpointContract(string Controller, string Action, string HttpMethod, string Template);
    private sealed record HttpEndpointContract(string HttpMethod, string Template);
}
