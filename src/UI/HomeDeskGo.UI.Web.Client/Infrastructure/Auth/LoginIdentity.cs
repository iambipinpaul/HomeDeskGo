using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HomeDeskGo.Contracts.Common.Auth;
using Microsoft.IdentityModel.Tokens;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

// Correlates requests and display data through token rotation. Only the server's
// JWT and active-session validators can authenticate these claims.
public sealed record LoginIdentity(string Tenant, string User, Guid Session)
{
    public const string ChangedMessage = "Your sign-in changed. Reload this page before trying again.";

    // Public correlation only. The browser sends the HttpOnly proof separately on both hub requests.
    public string NotificationBinding => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"notifications\0{Tenant}\0{User}\0{Session:N}")));

    public static LoginIdentity? FromClaims(IEnumerable<Claim> claims)
    {
        string? tenant = claims.FirstOrDefault(c => c.Type == AppClaimTypes.TenantId)?.Value;
        string? user = claims.FirstOrDefault(c => c.Type is ClaimTypes.NameIdentifier or "sub" or "nameid")?.Value;
        string? session = claims.FirstOrDefault(c => c.Type == AppClaimTypes.SessionId)?.Value;
        return !string.IsNullOrWhiteSpace(tenant) && !string.IsNullOrWhiteSpace(user) &&
            Guid.TryParseExact(session, "N", out Guid id) && id != Guid.Empty
            ? new LoginIdentity(tenant, user, id)
            : null;
    }

    public static LoginIdentity? FromToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            return FromClaims(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims);
        }
        catch (Exception ex) when (ex is ArgumentException or SecurityTokenException)
        {
            return null;
        }
    }

    public static bool SameLogin(string? original, string? current) =>
        FromToken(original) is { } login && login == FromToken(current);
}
