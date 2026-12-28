using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Features.RemoteDesktop;
using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Jobs;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Web.Configuration;
using HomeDeskGo.Contracts.Contracts.Auth;
using HomeDeskGo.Contracts.Contracts.RemoteDesktop;
using HomeDeskGo.Tests.Users;
using HomeDeskGo.UI.Web.Client.Features.Auth;
using HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OtpNet;
using Refit;

namespace HomeDeskGo.Tests.RemoteDesktop;

public sealed class PortalSessionTests
{
    [Fact]
    public async Task CatalogRequiresCompletedMfaAndRejectsTheSameCookiesAfterLogout()
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        // Windows TLS needs a named private key. The default import releases it with the certificate.
        using X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
        using var backend = new HttpClient(Transport(certificate));
        await using WebApplication app = BuildPortal(certificate, backend);
        await app.StartAsync();
        backend.BaseAddress = new Uri(Assert.Single(app.Urls));
        using var transport = Transport(certificate);
        using var browser = new HttpClient(transport) { BaseAddress = backend.BaseAddress };
        browser.DefaultRequestHeaders.Add("Origin", browser.BaseAddress.GetLeftPart(UriPartial.Authority));
        IAuthApi auth = RestService.For<IAuthApi>(browser);
        var enrollment = RestService.For<IInitialEnrollmentApi>(browser);
        IRemoteDesktopApi catalog = RestService.For<IRemoteDesktopApi>(browser);
        var credentials = new TokenRequest
        {
            Email = SeedDataConstants.RootUser.EmailAddress, Password = SeedDataConstants.DefaultPassword
        };

        var initial = (await auth.CreateTokenAsync(credentials)).Data!;
        Assert.Equal(InitialEnrollmentProof.PrimaryVerified, initial.Challenge?.Enrollment);
        Assert.Null(initial.Tokens);
        Assert.Null(transport.CookieContainer.GetCookies(browser.BaseAddress)["krafterSession"]);
        await AssertDeniedAsync(browser);
        var setup = (await enrollment.SetupAsync(new() { ChallengeId = initial.Challenge!.Id })).Data!;
        await AssertDeniedAsync(browser);
        var recovery = (await enrollment.ConfirmAsync(new()
        {
            ChallengeId = setup.EnrollmentId,
            Code = new Totp(Base32Encoding.ToBytes(setup.SharedKey)).ComputeTotp()
        })).Data!;
        await AssertDeniedAsync(browser);

        var pending = (await auth.CreateTokenAsync(credentials)).Data!;
        Assert.True(pending.RequiresTwoFactor);
        Assert.Null(pending.Challenge!.Enrollment);
        Assert.Null(transport.CookieContainer.GetCookies(browser.BaseAddress)["krafterSession"]);
        await AssertDeniedAsync(browser);
        await auth.CompleteTwoFactorAsync(new()
        {
            ChallengeId = pending.Challenge!.Id, Code = recovery.Codes[0], UseRecoveryCode = true
        });
        Assert.Equal(new ComputerSummary("desk", "Office"), Assert.Single((await catalog.GetComputersAsync()).Data!));

        // Keep an independent copy and prove it works before logout clears the browser's cookies.
        using var replay = new HttpClient(Transport(certificate)) { BaseAddress = browser.BaseAddress };
        replay.DefaultRequestHeaders.Add("Cookie", transport.CookieContainer.GetCookieHeader(browser.BaseAddress));
        using HttpResponseMessage allowed = await replay.GetAsync("/api/rdp/computers");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        await auth.LogoutAsync();
        Assert.Null(transport.CookieContainer.GetCookies(browser.BaseAddress)["krafterSession"]);
        await AssertDeniedAsync(browser);
        await AssertDeniedAsync(replay);
        await app.StopAsync();
    }

    private static async Task AssertDeniedAsync(HttpClient client)
    {
        using HttpResponseMessage denied = await client.GetAsync("/api/rdp/computers");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    private static HttpClientHandler Transport(X509Certificate2 certificate) => new()
    {
        AllowAutoRedirect = false,
        ServerCertificateCustomValidationCallback = (_, presented, _, _) => certificate.Equals(presented)
    };

    private static WebApplication BuildPortal(X509Certificate2 certificate, HttpClient backend)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        builder.Logging.ClearProviders();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Urls:RootUiUrl"] = "https://127.0.0.1",
            ["ConnectionStrings:appDb"] = "Host=localhost;Database=unused-portal-test;Username=test;Password=test",
            ["SecuritySettings:JwtSettings:Key"] = "portal-test-signing-key-at-least-32-characters",
            ["SecuritySettings:JwtSettings:TokenExpirationInMinutes"] = "60",
            ["SecuritySettings:JwtSettings:RefreshTokenExpirationInDays"] = "7",
            ["Rdp:Computers:0:Id"] = "desk", ["Rdp:Computers:0:Name"] = "Office",
            ["Rdp:Computers:0:Host"] = "127.0.0.1", ["Rdp:Computers:0:Port"] = "3389"
        });
        builder.AddBackendServices();
        IServiceCollection services = builder.Services;
        services.AddDesktopRelay();
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            options.Events = new BlazorJwtBearerEvents(BlazorHostingMode.SingleHost, async context =>
                context.Principal is not null && await context.HttpContext.RequestServices
                    .GetRequiredService<SessionValidator>().ValidateAsync(context.Principal, context.HttpContext.RequestAborted)));
        services.AddUiHostServices(builder.Configuration, BlazorHostingMode.SingleHost);

        // Keep the root initializer, real Identity stores and backend revocation call. Isolate external services.
        foreach (ServiceDescriptor worker in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                     d.ImplementationType != typeof(DefaultTenantInitializer)).ToArray())
            services.Remove(worker);
        UseMemoryStore<ApplicationDbContext>(services);
        UseMemoryStore<TenantDbContext>(services);
        services.AddSingleton<IJobService, IdentityTestContext.RecordingJobService>();
        services.RemoveAll<IDistributedCache>();
        services.AddDistributedMemoryCache();
        services.AddKeyedSingleton<IDataProtectionProvider>(TwoFactorProtectionOptions.ProviderKey, new EphemeralDataProtectionProvider());
        services.AddSingleton(_ => RestService.For<IAuthApi>(backend));

        WebApplication app = builder.Build();
        app.UseBackendMiddleware(builder.Configuration);
        app.UseMiddleware<AuthCookieMiddleware>();
        app.MapDiscoveredRoutes();
        app.MapClientSessionEndpoints();
        return app;
    }

    private static void UseMemoryStore<TContext>(IServiceCollection services) where TContext : DbContext
    {
        string database = Guid.NewGuid().ToString();
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options => options.UseInMemoryDatabase(database));
    }
}
