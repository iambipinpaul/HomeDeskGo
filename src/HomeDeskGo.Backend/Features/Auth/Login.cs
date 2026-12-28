using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class Login
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response<LoginResponse>> LoginAsync(TokenRequest request, string ipAddress, CancellationToken cancellationToken) =>
            twoFactor.PasswordLoginAsync(request, ipAddress, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGroup(ApiRoutes.Tokens).AddFluentValidationFilter().MapPost("/", async
                (TokenRequest request, HttpContext context, Handler handler) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                Response<LoginResponse> result = await handler.LoginAsync(request,
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown", context.RequestAborted);
                return Results.Json(result, statusCode: result.StatusCode);
            }).RequireRateLimiting("authentication").Produces<Response<LoginResponse>>();
        }
    }
}
