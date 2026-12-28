using System.IdentityModel.Tokens.Jwt;
using System.Text;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Web.Authentication;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HomeDeskGo.Tests.Auth;

public sealed class JwtValidationTests
{
    private const string Issuer = "https://issuer.example.test";
    private const string Audience = "urn:homedeskgo:test";
    private static readonly JwtSettings Settings = new()
    {
        Key = "Synthetic-signing-key-used-only-for-HomeDeskGo-tests-with-multiple-algorithms",
        TokenExpirationInMinutes = 10,
        Issuer = Issuer,
        Audience = Audience
    };

    [Theory]
    [InlineData(null, Audience, SecurityAlgorithms.HmacSha256)]
    [InlineData("https://other.example.test", Audience, SecurityAlgorithms.HmacSha256)]
    [InlineData(Issuer, null, SecurityAlgorithms.HmacSha256)]
    [InlineData(Issuer, "urn:other", SecurityAlgorithms.HmacSha256)]
    [InlineData(Issuer, Audience + "/", SecurityAlgorithms.HmacSha256)]
    [InlineData(Issuer, Audience, SecurityAlgorithms.HmacSha512)]
    public void BothHostsAndRefreshRejectUnexpectedTokenScopeOrAlgorithm(string? issuer, string? audience, string algorithm)
    {
        string token = Sign(issuer, audience, algorithm);
        AssertAccessRejected(token);
        Assert.Null(SessionTokenReader.Read(token, Settings));
    }

    [Fact]
    public void BothHostsAndRefreshRejectTokensSignedByAnotherKey()
    {
        string token = Sign(signingKey: "Untrusted-HomeDeskGo-test-key-with-the-same-token-claims");
        AssertAccessRejected(token);
        Assert.Null(SessionTokenReader.Read(token, Settings));
    }

    [Fact]
    public void FutureTokensCannotBeUsedForAccessOrRefresh()
    {
        string token = Sign(notBefore: DateTime.UtcNow.AddMinutes(1));
        AssertAccessRejected(token);
        Assert.Null(SessionTokenReader.Read(token, Settings));
    }

    [Fact]
    public void OnlySessionMaintenanceCanReadAnExpiredAccessToken()
    {
        string token = Sign(expires: DateTime.UtcNow.AddMinutes(-1));
        AssertAccessRejected(token);
        Assert.NotNull(SessionTokenReader.Read(token, Settings));
    }

    private static void AssertAccessRejected(string token)
    {
        var settings = Options.Create(Settings);
        IConfigureNamedOptions<JwtBearerOptions>[] hosts =
            [new ConfigureJwtBearerOptions(settings), new ConfigureBlazorJwtBearerOptions(settings)];
        foreach (var host in hosts)
        {
            var options = new JwtBearerOptions();
            host.Configure(JwtBearerDefaults.AuthenticationScheme, options);
            var validator = new JwtSecurityTokenHandler { MapInboundClaims = options.MapInboundClaims };
            Assert.ThrowsAny<SecurityTokenException>(() =>
                validator.ValidateToken(token, options.TokenValidationParameters, out _));
        }
    }

    private static string Sign(string? issuer = Issuer, string? audience = Audience,
        string algorithm = SecurityAlgorithms.HmacSha256, DateTime? notBefore = null, DateTime? expires = null,
        string? signingKey = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? Settings.Key));
        var token = new JwtSecurityToken(issuer, audience, notBefore: notBefore,
            expires: expires ?? DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, algorithm));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
