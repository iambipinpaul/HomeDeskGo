using System.Text;
using HomeDeskGo.Contracts.Common.Auth;
using Microsoft.IdentityModel.Tokens;

namespace HomeDeskGo.Backend.Features.Auth.Common;

public static class JwtValidation
{
    public static TokenValidationParameters CreateParameters(JwtSettings settings, bool allowExpired = false) => new()
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.Key)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateIssuer = true,
        ValidIssuer = settings.Issuer,
        ValidateAudience = true,
        ValidAudience = settings.Audience,
        IgnoreTrailingSlashWhenValidatingAudience = false,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        LifetimeValidator = (notBefore, expires, _, _) =>
        {
            DateTime now = DateTime.UtcNow;
            return expires.HasValue && (allowExpired || expires > now)
                && expires <= now.AddMinutes(settings.TokenExpirationInMinutes)
                && (!notBefore.HasValue || (notBefore <= now && notBefore < expires));
        }
    };
}
