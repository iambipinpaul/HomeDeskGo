using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Users;

public sealed class DeleteUser
{
    internal sealed class Handler(
        UserManager<ApplicationUser> userManager,
        ApplicationDbContext db) : IScopedHandler
    {
        public async Task<Response> DeleteAsync(string id, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApplicationUser? user = await userManager.FindByIdAsync(id);
            cancellationToken.ThrowIfCancellationRequested();
            if (user is null)
            {
                return new Response { IsError = true, Message = "User Not Found", StatusCode = 404 };
            }

            if (user.IsOwner)
            {
                return new Response { IsError = true, Message = "Owner cannot be deleted", StatusCode = 403 };
            }

            user.IsDeleted = true;
            // Reject stale Identity updates instead of allowing them to restore this row.
            user.AuthenticationVersion++;
            user.SecurityStamp = Guid.NewGuid().ToString();
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            db.Users.Update(user);

            List<ApplicationUserRole> userRoles = await db.UserRoles
                .Where(c => c.UserId == id)
                .ToListAsync(cancellationToken);

            foreach (ApplicationUserRole userRole in userRoles)
            {
                userRole.IsDeleted = true;
            }

            await db.SaveChangesAsync(cancellationToken);

            return new Response();
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder userGroup = endpointRouteBuilder.MapGroup(ApiRoutes.Users)
                .AddFluentValidationFilter();

            userGroup.MapDelete($"/{RouteSegment.ById}", async (
                    [FromRoute] string id,
                    [FromServices] Handler handler, CancellationToken cancellationToken) =>
                {
                    Response res = await handler.DeleteAsync(id, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response>()
                .MustHavePermission(PermissionAction.Delete, PermissionResource.Users);
        }
    }
}
