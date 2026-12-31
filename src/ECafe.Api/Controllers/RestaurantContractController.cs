using ECafe.Application.Features.Commands.RestaurantContract;
using ECafe.Application.Features.Queries.RestaurantContract;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Domain.Enums;
using ECafe.Infrastructure.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers
{
    public class RestaurantContractController : BaseController
    {
        [HasPermission(PermissionCode.ManageRestaurantContracts)]
        [RequireRole(RoleCode.SuperAdmin)]
        [HttpPost(ApiRoutes.RestaurantContract.Quote)]
        public async Task<IActionResult> Quote(int restaurantId, [FromBody] ContractPricingRequest request,
            [FromServices] IRestaurantContractService contracts, CancellationToken cancellationToken)
            => Ok(await contracts.QuoteAsync(restaurantId, request, cancellationToken));

        [HasPermission(Domain.Enums.PermissionCode.ManageRestaurantContracts)]
        [RequireRole(RoleCode.SuperAdmin)]
        [HttpPost(ApiRoutes.RestaurantContract.Create)]
        public async Task<IActionResult> Create(int restaurantId, [FromBody] CreateRestaurantContractCommand command)
        {
            command.RestaurantId = restaurantId;
            return Ok(await Mediator.Send(command));
        }

        [HasPermission(Domain.Enums.PermissionCode.ManageRestaurantContracts)]
        [RequireRole(RoleCode.SuperAdmin)]
        [HttpPut(ApiRoutes.RestaurantContract.Update)]
        public async Task<IActionResult> Update(int restaurantId, int contractId, [FromBody] UpdateRestaurantContractCommand command)
        {
            command.RestaurantId = restaurantId;
            command.ContractId = contractId;
            await Mediator.Send(command);
            return Ok();
        }

        [HasPermission(Domain.Enums.PermissionCode.ViewRestaurantContracts)]
        [HttpGet(ApiRoutes.RestaurantContract.GetByRestaurant)]
        public async Task<IActionResult> GetByRestaurant(int restaurantId)
            => Ok(await Mediator.Send(new GetRestaurantContractsQuery(restaurantId)));

        [HasPermission(Domain.Enums.PermissionCode.ViewRestaurantContracts)]
        [HttpGet(ApiRoutes.RestaurantContract.GetPagedByRestaurant)]
        public async Task<IActionResult> GetPagedByRestaurant(int restaurantId, [FromQuery] GetPagedRestaurantContractsQuery query)
        {
            query.RestaurantId = restaurantId;
            return Ok(await Mediator.Send(query));
        }

        [HasPermission(Domain.Enums.PermissionCode.ViewRestaurantContracts)]
        [HttpGet(ApiRoutes.RestaurantContract.GetActive)]
        public async Task<IActionResult> GetActive(int restaurantId)
            => Ok(await Mediator.Send(new GetActiveRestaurantContractQuery(restaurantId)));

        [HasPermission(Domain.Enums.PermissionCode.ViewRestaurantContracts)]
        [HttpGet(ApiRoutes.RestaurantContract.GetActions)]
        public async Task<IActionResult> GetActions(int restaurantId, int contractId)
            => Ok(await Mediator.Send(new GetRestaurantContractActionsQuery(restaurantId, contractId)));
    }
}
