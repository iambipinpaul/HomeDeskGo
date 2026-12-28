using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class ConfirmTwoFactorEnrollment
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response<RecoveryCodesResponse>> ConfirmAsync(
            string userId, TwoFactorRequest request, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            twoFactor.ConfirmEnrollmentAsync(userId, request, principal, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/confirm", async (
                TwoFactorRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                Response<RecoveryCodesResponse> result = await handler.ConfirmAsync(TwoFactorEndpoints.UserId(context), request, context.User, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            })
                .RequireAuthorization()
                .Produces<Response<RecoveryCodesResponse>>();
        }
    }
}
