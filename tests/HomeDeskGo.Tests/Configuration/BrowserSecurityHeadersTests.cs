using HomeDeskGo.Contracts.Common;
using HomeDeskGo.UI.Web.Infrastructure.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace HomeDeskGo.Tests.Configuration;

public sealed class BrowserSecurityHeadersTests
{
    [Fact]
    public async Task PortalUsesOneFreshNoncePerDocumentAndOnlyThePublicWebSocketOrigin()
    {
        await using WebApplication app = await StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        client.DefaultRequestHeaders.Host = "blue.example.test:8443";

        using HttpResponseMessage login = await client.GetAsync("/login");
        login.EnsureSuccessStatusCode();
        string nonce = await login.Content.ReadAsStringAsync();
        Assert.Equal(32, Convert.FromBase64String(nonce).Length);
        Assert.NotEqual(nonce, await client.GetStringAsync("/login"));
        Assert.True(login.Headers.CacheControl?.NoStore);
        Assert.False(login.Headers.Contains("Cross-Origin-Opener-Policy"));
        string policy = Assert.Single(login.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains($"script-src 'self' 'wasm-unsafe-eval' 'nonce-{nonce}';", policy);
        Assert.Contains("script-src-attr 'none';", policy);
        Assert.Contains("object-src 'none';", policy);
        Assert.Contains("base-uri 'self';", policy);
        Assert.Contains("form-action 'self';", policy);
        Assert.Contains("frame-ancestors 'none'; frame-src 'none';", policy);
        Assert.Contains("connect-src 'self' wss://blue.example.test:8443;", policy);
        Assert.Contains("style-src 'self' 'unsafe-inline'; font-src 'self' data:;", policy);
        Assert.DoesNotContain("internal-api", policy);

        client.DefaultRequestHeaders.Host = "other.invalid";
        using HttpResponseMessage other = await client.GetAsync("/login");
        Assert.DoesNotContain("other.invalid", Assert.Single(other.Headers.GetValues("Content-Security-Policy")));
    }

    [Theory]
    [InlineData("/desktop/home", false)]
    [InlineData("/remote-desktop/viewer.html?session=example", true)]
    [InlineData("/vendor/freerdp/sdl-freerdp.js", true)]
    public async Task OnlyViewerAssetsPermitSameOriginEmbeddingAndKeepWorkerIsolation(string path, bool viewer)
    {
        await using WebApplication app = await StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        client.DefaultRequestHeaders.Host = "app.example.test:8443";
        using HttpResponseMessage response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Opener-Policy")));
        Assert.Equal("require-corp", Assert.Single(response.Headers.GetValues("Cross-Origin-Embedder-Policy")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Resource-Policy")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(viewer ? "SAMEORIGIN" : "DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        string policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains(viewer ? "frame-ancestors 'self'; frame-src 'none';" : "frame-ancestors 'none'; frame-src 'self';", policy);
        Assert.Contains("worker-src 'self';", policy);
        Assert.Contains("connect-src 'self' wss://app.example.test:8443;", policy);
        Assert.DoesNotContain("google", policy);
        if (viewer) Assert.Contains("script-src 'self' 'wasm-unsafe-eval';", policy);
        else Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static async Task<WebApplication> StartAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(new AppUrls
        {
            RootUiUrl = "https://app.example.test:8443",
            TenantBaseDomain = "example.test",
            ServerApiBaseUrl = "http://internal-api:8080"
        });
        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseBrowserSecurityHeaders();
        app.UseRouting();
        app.MapGet("/login", (HttpContext context) => BrowserSecurityHeaders.GetImportMapNonce(context));
        app.MapGet("/desktop/home", (HttpContext context) => BrowserSecurityHeaders.GetImportMapNonce(context));
        app.MapGet("/remote-desktop/viewer.html", () => "viewer").ShortCircuit();
        app.MapGet("/vendor/freerdp/sdl-freerdp.js", () => "worker").ShortCircuit();
        await app.StartAsync();
        return app;
    }
}
