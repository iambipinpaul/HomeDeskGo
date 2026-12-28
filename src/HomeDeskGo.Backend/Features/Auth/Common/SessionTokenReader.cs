using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using HomeDeskGo.Contracts.Common.Auth;
using Microsoft.IdentityModel.Tokens;

namespace HomeDeskGo.Backend.Features.Auth.Common;

// Only refresh and logout may accept a signed token past its access expiry.
internal static class SessionTokenReader
{
    public static ClaimsPrincipal? Read(string token, JwtSettings settings)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var tokenHandler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        try
        {
            return tokenHandler.ValidateToken(token, JwtValidation.CreateParameters(settings, allowExpired: true), out _);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }
}
