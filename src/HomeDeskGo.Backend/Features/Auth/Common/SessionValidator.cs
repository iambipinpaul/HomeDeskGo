using System.Security.Claims;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.RemoteDesktop;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Web.Configuration;
using HomeDeskGo.Contracts.Common.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HomeDeskGo.Backend.Features.Auth.Common;

public sealed class SessionValidator(UserManager<ApplicationUser> users, ITenantGetterService tenant,
    IOptions<SecuritySettings> security, DesktopSessions? desktops = null)
{
    public async Task<bool> ValidateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default) =>
        await FindValidSessionAsync(principal, cancellationToken) is not null;

    internal async Task<(ApplicationUser User, long AuthenticatedAt)?> FindValidSessionAsync(
        ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(id) || principal.FindFirstValue(AppClaimTypes.TenantId) != tenant.Tenant.Id ||
            !tenant.Tenant.IsActive || tenant.Tenant.IsDeleted || tenant.Tenant.ValidUpto < DateTime.UtcNow ||
            !long.TryParse(principal.FindFirstValue(AppClaimTypes.AuthenticationTime), out long authenticatedAt) || authenticatedAt <= 0)
        {
            return null;
        }

        // The combined host enables per-login revocation for HTTP, realtime and queued
        // account operations. A different login for the same account stays valid.
        if (desktops is not null && await desktops.IsSignedOutAsync(principal, cancellationToken))
            return null;

        ApplicationUser? user = await users.FindByIdAsync(id);
        cancellationToken.ThrowIfCancellationRequested();
        if (user is not { IsActive: true, IsDeleted: false })
        {
            return null;
        }

        bool lockedOut = await users.IsLockedOutAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        bool valid = !lockedOut && (!security.Value.RequireConfirmedAccount || user.EmailConfirmed) &&
            int.TryParse(principal.FindFirstValue(AppClaimTypes.AuthenticationVersion), out int version) &&
            version == user.AuthenticationVersion &&
            (user.TwoFactorEnabled ? principal.FindFirstValue(AppClaimTypes.Mfa) == "true" : !security.Value.RequireTwoFactor);
        return valid ? (user, authenticatedAt) : null;
    }
}
