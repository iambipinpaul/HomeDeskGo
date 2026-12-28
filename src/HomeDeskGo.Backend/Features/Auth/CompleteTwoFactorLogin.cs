using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class CompleteTwoFactorLogin
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response<TokenResponse>> CompleteAsync(
            TwoFactorRequest request, string ipAddress, CancellationToken cancellationToken) =>
            twoFactor.CompleteLoginAsync(request, ipAddress, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/login", async (
                TwoFactorRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                Response<TokenResponse> result = await handler.CompleteAsync(request, context.Connection.RemoteIpAddress?.ToString() ?? "unknown", cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            })
                .AllowAnonymous()
                .Produces<Response<TokenResponse>>();
        }
    }
}
