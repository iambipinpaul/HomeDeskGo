using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Users;
using Microsoft.AspNetCore.Mvc;

namespace HomeDeskGo.Backend.Features.Users;

public sealed class UpdateUser
{
    internal sealed class Handler(IUserMutationService service) : IScopedHandler
    {
        public Task<Response> UpdateAsync(string id, CreateUserRequest request, CancellationToken cancellationToken)
            => service.UpdateAsync(id, request, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            RouteGroupBuilder userGroup = endpointRouteBuilder.MapGroup(ApiRoutes.Users)
                .AddFluentValidationFilter();

            userGroup.MapPut($"/{RouteSegment.ById}", async (
                    [FromRoute] string id,
                    [FromBody] CreateUserRequest request,
                    [FromServices] Handler handler,
                    CancellationToken cancellationToken) =>
                {
                    Response res = await handler.UpdateAsync(id, request, cancellationToken);
                    return Results.Json(res, statusCode: res.StatusCode);
                })
                .Produces<Response>()
                .MustHavePermission(PermissionAction.Update, PermissionResource.Users);
        }
    }
}
