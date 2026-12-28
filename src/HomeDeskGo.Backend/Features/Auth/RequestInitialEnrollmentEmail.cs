using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class RequestInitialEnrollmentEmail
{
    internal sealed class Handler(TwoFactorService twoFactor, RequestEnrollmentEmail.Handler delivery) : IScopedHandler
    {
        public Task<Response<TwoFactorChallengeResponse>> HandleAsync(InitialEnrollmentRequest request,
            CancellationToken cancellationToken) =>
            delivery.DeliverAsync(() => twoFactor.PrepareInitialEmailAsync(request, cancellationToken), cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/first-email", async (
                InitialEnrollmentRequest request, Handler handler, CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(request, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            }).AllowAnonymous().Produces<Response<TwoFactorChallengeResponse>>();
        }
    }
}
