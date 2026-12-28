using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.UI.Web.Client.Common.Constants;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;

namespace HomeDeskGo.Tests.Auth;

internal static class TokenTestData
{
    public static TokenResponse Create(string userId = "alice", bool expired = false, Guid? sessionId = null,
        string tenant = "test")
    {
        DateTime expiry = DateTime.UtcNow.AddMinutes(expired ? -5 : 30);
        var claims = new List<Claim> { new("sub", userId) };
        if (sessionId.HasValue)
        {
            claims.Add(new Claim(AppClaimTypes.SessionId, sessionId.Value.ToString("N")));
            claims.Add(new Claim(AppClaimTypes.TenantId, tenant));
            claims.Add(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")));
        }
        var token = new JwtSecurityToken(
            claims: claims,
            expires: expiry);
        return new TokenResponse(
            new JwtSecurityTokenHandler().WriteToken(token),
            $"refresh-{userId}-{Guid.NewGuid()}",
            DateTime.UtcNow.AddDays(1),
            expiry,
            []);
    }

    // Use the production writer and a fresh request for reads. No test depends on the cache key format.
    public static ValueTask SeedPermissionsAsync(HybridCache cache, TokenResponse login, List<string> permissions) =>
        new AuthStorageServiceServer(new TestContextAccessor(), cache)
            .CacheAuthTokens(login with { Permissions = permissions });

    public static ValueTask<ICollection<string>?> ReadPermissionsAsync(HybridCache cache, TokenResponse login)
    {
        var accessor = new TestContextAccessor();
        accessor.HttpContext!.Request.Headers.Cookie = $"{StorageConstants.Local.AuthToken}={login.Token}";
        return new AuthStorageServiceServer(accessor, cache).GetCachedPermissionsAsync();
    }

    private sealed class TestContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext();
    }
}
