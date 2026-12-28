using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class CancelTwoFactorEnrollment
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response> CancelAsync(
            string userId, CancelTwoFactorEnrollmentRequest request, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
            twoFactor.CancelEnrollmentAsync(userId, request, principal, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/cancel", async (
                CancelTwoFactorEnrollmentRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                Response result = await handler.CancelAsync(TwoFactorEndpoints.UserId(context), request, context.User, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            })
                .RequireAuthorization()
                .Produces<Response>();
        }
    }
}
