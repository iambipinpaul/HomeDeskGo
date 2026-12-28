using System.Security.Claims;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Features.RemoteDesktop;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Contracts.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HomeDeskGo.Backend.Features.Auth;

public sealed class RevokeSession
{
    internal sealed class Handler(ApplicationDbContext db, ITenantGetterService tenant,
        IOptions<JwtSettings> settings, TimeProvider clock, DesktopSessions? desktops = null) : IScopedHandler
    {
        public async Task RevokeAsync(string token, CancellationToken cancellationToken)
        {
            ClaimsPrincipal? principal = SessionTokenReader.Read(token, settings.Value);
            string? sessionId = principal?.FindFirstValue(AppClaimTypes.SessionId);
            string? userId = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            string? tenantId = tenant.Tenant.Id;
            if (principal is null || string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(sessionId) ||
                string.IsNullOrEmpty(tenantId) || principal.FindFirstValue(AppClaimTypes.TenantId) != tenantId)
                return;

            // Revoke even if the secret just rotated, but leave a later sign-in alone.
            await AccountAuthenticationTransaction.RunAsync(db, tenantId, userId, async () =>
            {
                var current = await db.UserRefreshTokens.SingleOrDefaultAsync(x => x.UserId == userId, cancellationToken);
                if (current is null || !current.BelongsToSession(sessionId)) return false;
                current.Revoke(clock.GetUtcNow().UtcDateTime);
                await db.SaveChangesAsync(cancellationToken);
                return true;
            }, cancellationToken);

            // A newer login may own the refresh row. Close only the signed-out login's streams.
            if (desktops is not null) await desktops.SignOutAsync(principal);
        }
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapPost($"{ApiRoutes.Tokens}/{RouteSegment.Revoke}", async (
                RevokeSessionRequest request, Handler handler, CancellationToken cancellationToken) =>
            {
                await handler.RevokeAsync(request.Token, cancellationToken);
                return Results.NoContent();
            }).AllowAnonymous().RequireRateLimiting("authentication");
        }
    }
}
