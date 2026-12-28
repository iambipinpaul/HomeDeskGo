using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class DeletePasskey
{
    internal sealed class Handler(PasskeyAccounts accounts, ApplicationDbContext db, TwoFactorService twoFactor) : IScopedHandler
    {
        public Task<Response> DeleteAsync(ClaimsPrincipal principal, DeletePasskeyRequest request, CancellationToken cancellationToken) =>
            accounts.WithManagementAccountAsync(principal, Response.Unauthorized("Sign in again."), async user =>
            {
                var credential = await accounts.FindCredentialAsync(user, request.CredentialId, cancellationToken);
                if (credential is null) return Response.NotFound("Passkey not found.");
                string? error = await accounts.VerifyChangeAsync(user, request.Proof, principal, cancellationToken);
                if (error is not null) return Response.Forbidden(error);

                db.UserPasskeys.Remove(credential);
                await twoFactor.RevokeSessionsAsync(user, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                return Response.Success("Passkey removed. Sign in again.");
            }, cancellationToken, Response.CustomError);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapPasskeyGroup().MapPost("/delete", async (
                DeletePasskeyRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                var result = await handler.DeleteAsync(context.User, request, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            }).RequireAuthorization().Produces<Response>();
        }
    }
}
