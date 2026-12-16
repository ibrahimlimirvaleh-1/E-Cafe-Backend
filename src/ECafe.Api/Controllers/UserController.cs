using ECafe.Domain.Enums;
using ECafe.Application.Features.Commands.User.ActivateStaff;
using ECafe.Application.Features.Commands.User.Create;
using ECafe.Application.Features.Commands.User.DeactivateStaff;
using ECafe.Application.Features.Commands.User.Delete;
using ECafe.Application.Features.Commands.User.UpdateProfile;
using ECafe.Application.Features.Commands.User.UpdateRole;
using ECafe.Application.Features.Commands.User.UpdateStaff;
using ECafe.Application.Features.Queries.Restaurant.GetAll;
using ECafe.Application.Features.Queries.User.GetAll;
using ECafe.Application.Features.Queries.User.GetProfile;
using ECafe.Application.Features.Queries.User.GetStaffDetail;
using ECafe.Infrastructure.Authorization;
using ECafe.Shared.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ApiRoutes = ECafe.Application.Routes.Routes;

namespace ECafe.Api.Controllers
{

    public class UserController : BaseController
    {
        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ManageStaff)]
        [HttpPost(ApiRoutes.User.Create)]
        public async Task<IActionResult> Create([FromForm] CreateUserCommand command)
        {
            await Mediator.Send(command);
            return Ok();
        }



        [RequireActiveRestaurantContract]
        [RequireRole(RoleCode.SuperAdmin)]
        [HasPermission(Domain.Enums.PermissionCode.ManageUsers)]
        [HttpDelete(ApiRoutes.User.Delete)]
        public async Task<IActionResult> Delete(int userId)
        {
            var command = new DeleteUserCommand { Id = userId };
            await Mediator.Send(command);
            return Ok();
        }

        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ManageStaff)]
        [HttpPatch(ApiRoutes.User.ActivateStaff)]
        public async Task<IActionResult> ActivateStaff(int restaurantId, int staffId)
        {
            await Mediator.Send(new ActivateStaffCommand(restaurantId, staffId));
            return Ok();
        }

        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ManageStaff)]
        [HttpPatch(ApiRoutes.User.DeactivateStaff)]
        public async Task<IActionResult> DeactivateStaff(int restaurantId, int staffId)
        {
            await Mediator.Send(new DeactivateStaffCommand(restaurantId, staffId));
            return Ok();
        }

        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ManageStaff)]
        [HttpPut(ApiRoutes.User.UpdateStaff)]
        public async Task<IActionResult> UpdateStaff(int restaurantId, int staffId, [FromForm] UpdateStaffCommand command)
        {
            command.RestaurantId = restaurantId;
            command.StaffId = staffId;

            return Ok(await Mediator.Send(command));
        }

        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ManageStaff)]
        [HttpPatch(ApiRoutes.User.UpdateRole)]
        public async Task<IActionResult> UpdateRole(int userId, [FromQuery] int roleId, [FromQuery] int? restaurantId = null)
        {
            var command = new UpdateRoleCommand
            {
                UserId = userId,
                RoleId = roleId,
                RestaurantId = restaurantId
            };
            return Ok(await Mediator.Send(command));
        }

        [HasPermission(Domain.Enums.PermissionCode.ManageUsers)]
        [HttpGet(ApiRoutes.User.GetAll)]
        public async Task<IActionResult> GetAll([FromQuery] GetAllUsersQuery query)
        {
            var result = await Mediator.Send(query);
            return Ok(result);
        }

        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ViewRestaurantInfo)]
        [HttpGet(ApiRoutes.User.GetStaff)]
        public async Task<IActionResult> GetStaff(int restaurantId)
        {
            var role = User.GetRoleId();
            var result = await Mediator.Send(new GetRestaurantStaffQuery(restaurantId, role));
            return Ok(result);
        }

        [Authorize]
        [HttpGet(ApiRoutes.User.GetProfile)]
        public async Task<IActionResult> GetProfile()
        {
            var userId = User.GetUserId();
            var result = await Mediator.Send(new GetProfileQuery(userId));
            return Ok(result);
        }

        [Authorize]
        [HttpPut(ApiRoutes.User.UpdateProfile)]
        public async Task<IActionResult> UpdateProfile([FromForm] UpdateProfileCommand command)
        {
            command.UserId = User.GetUserId();
            await Mediator.Send(command);
            return Ok();
        }

        [RequireActiveRestaurantContract]
        [HasPermission(Domain.Enums.PermissionCode.ViewRestaurantInfo)]
        [HttpGet(ApiRoutes.User.GetStaffDetail)]

        public async Task<IActionResult> GetStaffDetail(int restaurantId, int staffId)
        {
            var result = await Mediator.Send(new GetStaffDetailQuery(restaurantId, staffId));
            return Ok(result);
        }
    }
}
