using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Roles;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Roles;

public sealed class UpdateRolePermissions
{
    internal sealed class Handler(
        RoleManager<ApplicationRole> roleManager,
        ApplicationDbContext db,
        RolePermissionService permissionService) : IScopedHandler
    {
        public async Task<Response> UpdatePermissionsAsync(
            UpdateRolePermissionsRequest request,
            CancellationToken cancellationToken)
        {
            ApplicationRole? role = await roleManager.FindByIdAsync(request.RoleId);

            if (role is null)
            {
                return new Response { IsError = true, StatusCode = 404, Message = "Role Not Found" };
            }

            if (role.Name == RoleConstants.Admin)
            {
                return new Response
                {
                    IsError = true, StatusCode = 403, Message = "Not allowed to modify Permissions for this Role."
                };
            }

            await using var transaction = await DomainTransaction.BeginAsync(db, cancellationToken);
            Response permissions = await permissionService.SynchronizeAsync(role.Id, request.Permissions, cancellationToken);
            if (permissions.IsError)
            {
                return permissions;
            }

            // Disjoint claim changes still replace one set. Compete on the same row as RoleManager.UpdateAsync.
            role.ConcurrencyStamp = Guid.NewGuid().ToString();
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Response.Conflict("The role changed. Reload its permissions and try again.");
            }

            return new Response { Message = "Role permissions updated successfully" };
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder roleGroup = endpointRouteBuilder.MapGroup(ApiRoutes.Roles)
                .AddFluentValidationFilter();

            roleGroup.MapPut("/permissions", async (
                    [FromBody] UpdateRolePermissionsRequest request,
                    [FromServices] Handler handler,
                    CancellationToken cancellationToken) =>
                {
                    Response res = await handler.UpdatePermissionsAsync(request, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response>()
                .MustHavePermission(PermissionAction.Update, PermissionResource.RoleClaims);
        }
    }
}
