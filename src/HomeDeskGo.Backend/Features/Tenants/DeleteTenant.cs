using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Tenants;

public sealed class DeleteTenant
{
    internal sealed class Handler(TenantDbContext dbContext) : IScopedHandler
    {
        public async Task<Response> DeleteAsync(string id, CancellationToken cancellationToken = default)
        {
            Tenant? tenant = await dbContext.Tenants.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
            if (tenant is null)
            {
                return Response.BadRequest(
                    "Unable to find tenant, please try again later or contact support.");
            }

            if (tenant.Id == SeedDataConstants.RootTenant.Id)
            {
                return Response.Forbidden(
                    "You cannot delete the root tenant.");
            }

            tenant.IsDeleted = true;
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                dbContext.Entry(tenant).State = EntityState.Detached;
                return Response.Conflict("The tenant has already been deleted.");
            }
            return new Response();
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder tenant = endpointRouteBuilder.MapGroup(ApiRoutes.Tenants).AddFluentValidationFilter();

            tenant.MapDelete($"/{RouteSegment.ById}", async
                ([FromRoute] string id,
                    [FromServices] Handler handler, CancellationToken cancellationToken) =>
                {
                    Response res = await handler.DeleteAsync(id, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response>()
                .MustHavePermission(PermissionAction.Delete, PermissionResource.Tenants);
        }
    }
}
