using System.Security.Claims;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class RenamePasskey
{
    internal sealed class Handler(PasskeyAccounts accounts, ApplicationDbContext db) : IScopedHandler
    {
        public Task<Response> RenameAsync(ClaimsPrincipal principal, RenamePasskeyRequest request, CancellationToken cancellationToken) =>
            accounts.WithManagementAccountAsync(principal, Response.Unauthorized("Sign in again."), async user =>
            {
                var credential = await accounts.FindCredentialAsync(user, request.CredentialId, cancellationToken);
                if (credential is null) return Response.NotFound("Passkey not found.");
                credential.Data.Name = request.Name.Trim();
                await db.SaveChangesAsync(cancellationToken);
                return Response.Success("Passkey renamed.");
            }, cancellationToken);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapPasskeyGroup().MapPost("/rename", async (
                RenamePasskeyRequest request, HttpContext context, Handler handler, CancellationToken cancellationToken) =>
            {
                var result = await handler.RenameAsync(context.User, request, cancellationToken);
                return Results.Json(result, statusCode: result.StatusCode);
            }).RequireAuthorization().Produces<Response>();
        }
    }
}
