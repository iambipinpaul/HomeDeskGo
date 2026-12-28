using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class BeginTwoFactorEnrollment
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response<TwoFactorSetupResponse>> BeginAsync(
            string userId, TwoFactorManagementRequest request, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            twoFactor.BeginEnrollmentAsync(userId, request, principal, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/setup", async (
                TwoFactorManagementRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                Response<TwoFactorSetupResponse> result = await handler.BeginAsync(TwoFactorEndpoints.UserId(context), request, context.User, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            })
                .RequireAuthorization()
                .Produces<Response<TwoFactorSetupResponse>>();
        }
    }
}
