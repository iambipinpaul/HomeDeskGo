using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Roles;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Roles;

public sealed class DeleteRole
{
    internal sealed class Handler(
        RoleManager<ApplicationRole> roleManager,
        ApplicationDbContext db) : IScopedHandler
    {
        public async Task<Response> DeleteAsync(string id, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApplicationRole? role = await roleManager.FindByIdAsync(id);
            cancellationToken.ThrowIfCancellationRequested();

            if (role is null)
            {
                return Response.NotFound("Role Not Found");
            }

            if (RoleConstants.IsDefault(role.Name!))
            {
                return Response.Forbidden($"Not allowed to delete {role.Name} Role.");
            }

            role.IsDeleted = true;
            // An edit loaded before deletion must fail Identity's full-row concurrency check.
            role.ConcurrencyStamp = Guid.NewGuid().ToString();
            db.Roles.Update(role);

            List<ApplicationRoleClaim> krafterRoleClaims = await db.RoleClaims
                .Where(c => c.RoleId == id &&
                            c.ClaimType == AppClaimTypes.Permission)
                .ToListAsync(cancellationToken);
            foreach (ApplicationRoleClaim krafterRoleClaim in krafterRoleClaims)
            {
                krafterRoleClaim.IsDeleted = true;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return Response.Conflict("The role changed. Reload it and try again.");
            }
            return new Response();
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder roleGroup = endpointRouteBuilder.MapGroup(ApiRoutes.Roles)
                .AddFluentValidationFilter();

            roleGroup.MapDelete($"/{RouteSegment.ById}", async
                ([FromRoute] string id,
                    [FromServices] Handler handler, CancellationToken cancellationToken) =>
                {
                    Response res = await handler.DeleteAsync(id, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response>()
                .MustHavePermission(PermissionAction.Delete, PermissionResource.Roles);
        }
    }
}
