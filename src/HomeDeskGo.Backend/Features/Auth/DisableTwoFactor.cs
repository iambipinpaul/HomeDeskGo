using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class DisableTwoFactor
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response> DisableAsync(
            string userId, TwoFactorManagementRequest request, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            twoFactor.DisableAsync(userId, request, principal, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/disable", async (
                TwoFactorManagementRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                Response result = await handler.DisableAsync(TwoFactorEndpoints.UserId(context), request, context.User, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            })
                .RequireAuthorization()
                .Produces<Response>();
        }
    }
}
