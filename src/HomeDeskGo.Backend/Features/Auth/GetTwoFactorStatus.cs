using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class GetTwoFactorStatus
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response<TwoFactorStatusResponse>> GetAsync(
            string userId, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            twoFactor.StatusAsync(userId, principal, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapGet("/status", async (
                HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                Response<TwoFactorStatusResponse> result = await handler.GetAsync(TwoFactorEndpoints.UserId(context), context.User, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            })
                .RequireAuthorization()
                .Produces<Response<TwoFactorStatusResponse>>();
        }
    }
}
