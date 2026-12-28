using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class BeginInitialEnrollment
{
    internal sealed class Handler(TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response<TwoFactorSetupResponse>> HandleAsync(InitialEnrollmentRequest request,
            CancellationToken cancellationToken) =>
            twoFactor.BeginInitialEnrollmentAsync(request, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapTwoFactorGroup().MapPost("/first-setup", async (
                InitialEnrollmentRequest request, Handler handler, CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(request, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            }).AllowAnonymous().Produces<Response<TwoFactorSetupResponse>>();
        }
    }
}
