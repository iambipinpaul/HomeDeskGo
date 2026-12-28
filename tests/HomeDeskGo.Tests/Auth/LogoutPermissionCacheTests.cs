using System.Net;
using System.Security.Claims;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.UI.Web.Client.Common.Constants;
using HomeDeskGo.UI.Web.Client.Features.Auth;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Refit;

namespace HomeDeskGo.Tests.Auth;

public sealed class LogoutPermissionCacheTests
{
    [Theory]
    [InlineData(BlazorHostingMode.SplitHost, false)]
    [InlineData(BlazorHostingMode.SplitHost, true)]
    [InlineData(BlazorHostingMode.SingleHost, false)]
    [InlineData(BlazorHostingMode.SingleHost, true)]
    public async Task AnonymousLogoutClearsForgedCookiesWithoutEvictingRootPermissions(BlazorHostingMode mode, bool expired)
    {
        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        { ApplicationName = typeof(LogoutPermissionCacheTests).Assembly.GetName().Name, EnvironmentName = "Production" });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddRouting();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHybridCache();
        builder.Services.AddScoped<IAuthStorageService, AuthStorageServiceServer>();
        using var backend = new HttpClient(new NoBackendCalls()) { BaseAddress = new Uri("https://backend.example.test") };
        builder.Services.AddSingleton(RestService.For<IAuthApi>(backend));
        builder.Services.AddScoped<IAuthApiService, ServerAuthApiService>();
        await using WebApplication app = builder.Build();
        if (mode == BlazorHostingMode.SplitHost) app.MapAuthTokenBffEndpoints();
        else app.MapClientSessionEndpoints();
        HybridCache cache = app.Services.GetRequiredService<HybridCache>();
        List<string> rootPermissions = ["Permissions.Tenants.View"];
        TokenResponse root = TokenTestData.Create("root", expired, Guid.NewGuid());
        await TokenTestData.SeedPermissionsAsync(cache, root, rootPermissions);
        await app.StartAsync();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseCookies = false })
            { BaseAddress = new Uri(app.Urls.Single()) };
            // A readable legacy cookie has no session to revoke. Anonymous cleanup is entirely local.
            string forged = TokenTestData.Create("root", expired).Token;
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/tokens/logout");
            request.Headers.Add("Cookie", $"{StorageConstants.Local.AuthToken}={forged}; " +
                $"{StorageConstants.Local.RefreshToken}=untrusted-placeholder");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(5, response.Headers.GetValues("Set-Cookie").Count());
            Assert.Equal(rootPermissions, await TokenTestData.ReadPermissionsAsync(cache, root));
        }
        finally { await app.StopAsync(); }
    }

    [Theory]
    [InlineData(true, "alice", "alice")]
    [InlineData(true, "alice", "root")]
    [InlineData(false, "alice", "root")]
    [InlineData(true, null, "root")]
    public async Task SharedCacheEvictionUsesOnlyTheAuthenticatedPrincipal(bool authenticated, string? principalId, string cookieId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache cache = provider.GetRequiredService<HybridCache>();
        List<string> alicePermissions = ["Permissions.Users.View"];
        List<string> rootPermissions = ["Permissions.Tenants.View"];
        TokenResponse alice = TokenTestData.Create("alice", sessionId: Guid.NewGuid());
        TokenResponse root = TokenTestData.Create("root", sessionId: Guid.NewGuid());
        await TokenTestData.SeedPermissionsAsync(cache, alice, alicePermissions);
        await TokenTestData.SeedPermissionsAsync(cache, root, rootPermissions);
        var context = new DefaultHttpContext
        {
            // Model the identity supplied by authentication middleware independently of cookie text.
            User = new ClaimsPrincipal(new ClaimsIdentity(
                principalId is null ? [] : MfaHarness.Principal(alice).Claims,
                authenticated ? "validated-test-principal" : null))
        };
        context.Request.Headers.Cookie = $"{StorageConstants.Local.AuthToken}={(cookieId == "alice" ? alice : root).Token}; " +
            $"{StorageConstants.Local.RefreshToken}=untrusted-placeholder";
        var storage = new AuthStorageServiceServer(new HttpContextAccessor { HttpContext = context }, cache);

        await storage.ClearCacheAsync();

        Assert.Equal(5, context.Response.Headers.SetCookie.Count);
        Assert.Null(await storage.GetCachedAuthTokenAsync());
        Assert.Null(await storage.GetCachedRefreshTokenAsync());
        Assert.Empty((await storage.GetCachedPermissionsAsync())!);
        if (authenticated && principalId == "alice")
            Assert.Empty((await TokenTestData.ReadPermissionsAsync(cache, alice))!);
        else
            Assert.Equal(alicePermissions, await TokenTestData.ReadPermissionsAsync(cache, alice));
        Assert.Equal(rootPermissions, await TokenTestData.ReadPermissionsAsync(cache, root));
    }

    [Fact]
    public async Task LoggingOutKeepsPermissionsForAnotherLoginOfTheSameUser()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        var accessor = new HttpContextAccessor();
        var storage = new AuthStorageServiceServer(accessor, provider.GetRequiredService<HybridCache>());
        const string permission = "Permissions.Users.View";

        async Task<DefaultHttpContext> CreateLoginAsync()
        {
            Guid id = Guid.NewGuid();
            var tokens = TokenTestData.Create("alice", sessionId: id) with { Permissions = [permission] };
            ClaimsPrincipal principal = MfaHarness.Principal(tokens);
            accessor.HttpContext = new DefaultHttpContext { User = principal };
            await storage.CacheAuthTokens(tokens);

            // Use a new request so per-request items cannot hide a cache miss.
            var request = new DefaultHttpContext { User = principal };
            request.Request.Headers.Cookie = $"krafterSession={id:N}; " +
                $"{StorageConstants.Local.AuthToken}.{id:N}={tokens.Token}";
            return request;
        }

        var first = await CreateLoginAsync();
        var other = await CreateLoginAsync();
        accessor.HttpContext = other;
        Assert.Contains(permission, await storage.GetCachedPermissionsAsync() ?? []);

        accessor.HttpContext = first;
        await storage.ClearCacheAsync();

        accessor.HttpContext = other;
        Assert.Contains(permission, await storage.GetCachedPermissionsAsync() ?? []);
    }

    [Fact]
    public async Task LogoutCannotRemoveTheSameUserAndSessionIdentifiersInAnotherTenant()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        await using ServiceProvider provider = services.BuildServiceProvider();
        HybridCache cache = provider.GetRequiredService<HybridCache>();
        Guid session = Guid.NewGuid();
        TokenResponse first = TokenTestData.Create(sessionId: session, tenant: "first");
        TokenResponse second = TokenTestData.Create(sessionId: session, tenant: "second");
        await TokenTestData.SeedPermissionsAsync(cache, first, ["First"]);
        await TokenTestData.SeedPermissionsAsync(cache, second, ["Second"]);
        var context = new DefaultHttpContext { User = MfaHarness.Principal(first) };
        var storage = new AuthStorageServiceServer(new HttpContextAccessor { HttpContext = context }, cache);

        Assert.Equal(["First"], await TokenTestData.ReadPermissionsAsync(cache, first));
        await storage.ClearCacheAsync();
        Assert.Empty((await TokenTestData.ReadPermissionsAsync(cache, first))!);
        Assert.Equal(["Second"], await TokenTestData.ReadPermissionsAsync(cache, second));
    }

    private sealed class NoBackendCalls : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Cookie cleanup must not require a backend request.");
    }
}
