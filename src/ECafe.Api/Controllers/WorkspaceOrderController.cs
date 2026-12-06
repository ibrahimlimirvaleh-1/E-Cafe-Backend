using ECafe.Application.DTOs.Order;
using ECafe.Application.DTOs.Lookup;
using ECafe.Application.Features.Queries.Order;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers;

[Authorize]
[HasPermission(PermissionCode.ViewReports)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WorkspaceOrderController : BaseController
{
    /// <summary>Secilmis restoran serhedinde faktiki sifaris yaratma menbelerini aktiv dilde yalniz oxuma metadatasi kimi qaytarir.</summary>
    [HttpGet(ApiRoutes.WorkspaceOrder.Sources)]
    [ProducesResponseType(typeof(IReadOnlyList<LookupItemResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Sources([FromRoute] int restaurantId, CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new GetWorkspaceOrderSourcesQuery(restaurantId), cancellationToken));

    /// <summary>Yalniz cari idareci roluna uygun restoran secimlerini sehifelenmis qaytarir.</summary>
    [HttpGet(ApiRoutes.WorkspaceOrder.Restaurants)]
    [ProducesResponseType(typeof(PaginatedList<WorkspaceRestaurantOption>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Restaurants([FromQuery] WorkspaceRestaurantRequest request, CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new GetWorkspaceOrderRestaurantsQuery(request), cancellationToken));

    /// <summary>Administrator, sahibkar ve menecere secilmis restoranin yalniz oxuma sifaris siyahisini qaytarir.</summary>
    /// <remarks>From/To restoranin yerli tarixleridir, her ikisi birlikde verilir; maksimum 92 gun, standart son 30 gun. PageSize maksimum 50-dir. Search sifaris ID-si ve masa adi/nomresi ucundur. Emeliyyat icazelerini genislendirmir.</remarks>
    [HttpGet(ApiRoutes.WorkspaceOrder.List)]
    [ProducesResponseType(typeof(PaginatedList<WorkspaceOrderListItem>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromRoute] int restaurantId, [FromQuery] WorkspaceOrderRequest request,
        CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new GetWorkspaceOrdersQuery(restaurantId, request), cancellationToken));

    /// <summary>Eyni restoran serhedinde sifaris detali ve masa hesabini qaytarir; stok ve odenis emeliyyati etmir.</summary>
    [HttpGet(ApiRoutes.WorkspaceOrder.Detail)]
    [ProducesResponseType(typeof(WorkspaceOrderDetailResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Detail([FromRoute] int restaurantId, [FromRoute] int orderId, CancellationToken cancellationToken)
        => Ok(await Mediator.Send(new GetWorkspaceOrderQuery(restaurantId, orderId), cancellationToken));
}
