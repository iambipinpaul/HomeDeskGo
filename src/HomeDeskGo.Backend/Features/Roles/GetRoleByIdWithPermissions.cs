using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Roles;
using Mapster;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Roles;

public sealed class GetRoleByIdWithPermissions
{
    internal sealed class Handler(
        RoleManager<ApplicationRole> roleManager,
        ApplicationDbContext db) : IScopedHandler
    {
        public async Task<Response<RoleDto>> GetByIdWithPermissionsAsync(
            string roleId,
            CancellationToken cancellationToken)
        {
            ApplicationRole? role = await roleManager.Roles.SingleOrDefaultAsync(x => x.Id == roleId, cancellationToken);

            if (role is null)
            {
                return new Response<RoleDto> { IsError = true, StatusCode = 404, Message = "Role Not Found" };
            }

            RoleDto roleDto = role.Adapt<RoleDto>();

            roleDto.Permissions = await db.RoleClaims
                .Where(c => c.RoleId == roleId &&
                            c.ClaimType == AppClaimTypes.Permission &&
                            c.IsDeleted == false)
                .Select(c => c.ClaimValue!)
                .ToListAsync(cancellationToken);

            return new Response<RoleDto> { Data = roleDto };
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder roleGroup = endpointRouteBuilder.MapGroup(ApiRoutes.Roles)
                .AddFluentValidationFilter();

            roleGroup.MapGet($"/{RouteSegment.RolePermissions}", async (
                    [FromRoute] string roleId,
                    [FromServices] Handler handler,
                    CancellationToken cancellationToken) =>
                {
                    Response<RoleDto> res = await handler.GetByIdWithPermissionsAsync(roleId, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response<RoleDto>>()
                .MustHavePermission(PermissionAction.View, PermissionResource.RoleClaims);
        }
    }
}
