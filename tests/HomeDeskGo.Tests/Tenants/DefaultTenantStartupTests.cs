using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using HomeDeskGo.Backend.Common.Auth;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Auth;
using HomeDeskGo.Backend.Features.Users;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Jobs;
using HomeDeskGo.Backend.Infrastructure.Notifications;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Web.Configuration;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Tests.Users;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeDeskGo.Tests.Tenants;

public sealed class DefaultTenantStartupTests
{
    private const string BootstrapPassword = "BootstrapStartupTestPassword1!";

    [Fact]
    public async Task ProductionComposeSettingsDeliverMailAndPreserveTheOwnerAfterBootstrapSecretRemoval()
    {
        var store = new InMemoryDatabaseRoot();
        Dictionary<string, string?> settings = ComposeSettings();
        DirectoryInfo pickup = Directory.CreateTempSubdirectory("homedeskgo-mail-");
        try
        {
            await using WebApplication first = BuildApp(composeSettings: settings, store: store);
            await first.StartAsync();
            await using AsyncServiceScope scope = first.Services.CreateAsyncScope();
            SetTenant(scope.ServiceProvider, SeedDataConstants.RootTenant.Id);
            ApplicationUser owner = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync();
            Assert.Equal("owner@example.test", owner.Email);
            Assert.True(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>()
                .CheckPasswordAsync(owner, BootstrapPassword));

            SmtpClient smtp = scope.ServiceProvider.GetRequiredService<SmtpClient>();
            Assert.Equal("smtp.example.test", smtp.Host);
            Assert.Equal(587, smtp.Port);
            Assert.True(smtp.EnableSsl);
            NetworkCredential credentials = Assert.IsType<NetworkCredential>(smtp.Credentials);
            Assert.Equal("test-mail-user", credentials.UserName);
            Assert.Equal("test-mail-password", credentials.Password);
            // Use a local pickup directory so even a misconfigured example cannot send mail.
            smtp.EnableSsl = false;
            smtp.DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory;
            smtp.PickupDirectoryLocation = pickup.FullName;
            await scope.ServiceProvider.GetRequiredService<IEmailService>()
                .SendEmailAsync("recipient@example.test", "Test invitation", "Test", CancellationToken.None);
            string message = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(pickup.FullName)));
            Assert.Contains("sender@example.test", message);
            Assert.Contains("HomeDesk Go", message);
            Assert.Contains("recipient@example.test", message);

            await first.StopAsync();
            Assert.True(settings.Remove("Bootstrap:RootPassword"));
            Assert.True(settings.Remove("Bootstrap:RootEmail"));
            await using WebApplication restart = BuildApp(composeSettings: settings, store: store);
            await restart.StartAsync();
            await using AsyncServiceScope after = restart.Services.CreateAsyncScope();
            SetTenant(after.ServiceProvider, SeedDataConstants.RootTenant.Id);
            ApplicationUser existing = await after.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync();
            Assert.Equal(owner.Id, existing.Id);
            Assert.Equal(owner.Email, existing.Email);
            Assert.Equal(owner.PasswordHash, existing.PasswordHash);
        }
        finally { pickup.Delete(recursive: true); }
    }

    [Fact]
    public async Task WithoutSmtpPasswordChangesWorkAndMailFlowsCannotQueueOrExposeCredentials()
    {
        var settings = ComposeSettings().Where(pair => !pair.Key.StartsWith("SMTPEmailSettings:", StringComparison.Ordinal))
            .ToDictionary();
        await using WebApplication app = BuildApp(composeSettings: settings);
        await app.StartAsync();
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        SetTenant(services, SeedDataConstants.RootTenant.Id);
        var db = services.GetRequiredService<ApplicationDbContext>();
        ApplicationUser owner = await db.Users.SingleAsync();
        Assert.Null(services.GetService<SmtpClient>());

        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        string? expected = null;
        foreach (string email in new[] { owner.Email!, "unknown@example.test" })
        {
            using var reply = await client.PostAsJsonAsync("/api/users/forgot-password", new { email });
            Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
            string body = await reply.Content.ReadAsStringAsync();
            expected ??= body;
            Assert.Equal(expected, body);
            Assert.Contains("Password recovery by email is unavailable.", body);
            Assert.DoesNotContain(email, body);
            Assert.DoesNotContain("Token=", body);
        }

        var verification = await services.GetRequiredService<RequestInitialEnrollmentEmail.Handler>()
            .HandleAsync(new() { ChallengeId = "unknown" }, CancellationToken.None);
        Assert.Equal(503, verification.StatusCode);
        Assert.Null(verification.Data);
        var invitation = await services.GetRequiredService<CreateUser.Handler>().CreateAsync(
            new() { FirstName = "New", LastName = "User", Email = "new@example.test" }, CancellationToken.None);
        Assert.Equal(503, invitation.StatusCode);
        Assert.Single(await db.Users.ToListAsync());

        services.GetRequiredService<ICurrentUserInitializer>().SetCurrentUserId(owner.Id);
        const string changed = "NewOwnerPassword1!";
        var result = await services.GetRequiredService<ChangePassword.Handler>().ChangePasswordAsync(
            new() { Password = BootstrapPassword, NewPassword = changed, ConfirmNewPassword = changed });
        Assert.False(result.IsError);
        Assert.True(await services.GetRequiredService<UserManager<ApplicationUser>>().CheckPasswordAsync(owner, changed));
        Assert.Empty(services.GetRequiredService<IdentityTestContext.RecordingJobService>().Emails);
    }

    private static Dictionary<string, string?> ComposeSettings()
    {
        // Only grant the host values passed through by the web service in the shipped example.
        // The separate certificate volume and optional integrations are outside this fixture.
        var inputs = new Dictionary<string, string?>
        {
            ["Urls__RootUiUrl"] = "https://portal.example.test",
            ["ConnectionStrings__appDb"] = "Host=localhost;Database=unused-startup-test;Username=test;Password=test",
            ["SecuritySettings__JwtSettings__Key"] = "production-fixture-signing-key-over-32-bytes",
            ["Bootstrap__RootPassword"] = BootstrapPassword,
            ["Bootstrap__RootEmail"] = "owner@example.test",
            ["TickerQBasicAuth__Username"] = "fixture-operator",
            ["TickerQBasicAuth__Password"] = "fixture-dashboard-password",
            ["SMTPEmailSettings__Host"] = "smtp.example.test",
            ["SMTPEmailSettings__Port"] = "587",
            ["SMTPEmailSettings__UserName"] = "test-mail-user",
            ["SMTPEmailSettings__Password"] = "test-mail-password",
            ["SMTPEmailSettings__SenderEmail"] = "sender@example.test",
            ["SMTPEmailSettings__SenderName"] = "HomeDesk Go"
        };
        string[] entries = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "compose.example.yaml"))
            .SkipWhile(line => line != "  homedeskgo:")
            .SkipWhile(line => line != "    environment:").Skip(1)
            .TakeWhile(line => line.StartsWith("      - ", StringComparison.Ordinal))
            .Select(line => line[8..]).ToArray();
        Assert.DoesNotContain(entries, entry => entry.StartsWith("Urls__ApiBaseUrl", StringComparison.OrdinalIgnoreCase));
        return entries.Where(inputs.ContainsKey).ToDictionary(key => key.Replace("__", ":"), key => inputs[key]);
    }

    [Fact]
    public async Task SharedBackendStartupAwaitsRootProvisioningInAnIndependentTenantScope()
    {
        var pause = new PauseFirstSave();
        await using WebApplication app = BuildApp(pause);
        await AddRegistryAsync(app);
        await using AsyncServiceScope unrelated = app.Services.CreateAsyncScope();
        SetTenant(unrelated.ServiceProvider, "unrelated");
        ApplicationDbContext unrelatedDb = unrelated.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));

        Task starting = app.StartAsync(deadline.Token);
        try
        {
            await pause.Entered.Task.WaitAsync(deadline.Token);
            Assert.False(starting.IsCompleted);
            Assert.False(app.Lifetime.ApplicationStarted.IsCancellationRequested);
            pause.Resume.TrySetResult();
            await starting.WaitAsync(deadline.Token);

            await using AsyncServiceScope root = app.Services.CreateAsyncScope();
            SetTenant(root.ServiceProvider, SeedDataConstants.RootTenant.Id);
            ApplicationUser owner = await root.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users.SingleAsync();
            Assert.Equal(SeedDataConstants.RootUser.Id, owner.Id);
            Assert.True(await root.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>()
                .CheckPasswordAsync(owner, BootstrapPassword));
            Assert.Empty(await unrelatedDb.Users.ToListAsync());
            Assert.Equal("unrelated", unrelated.ServiceProvider.GetRequiredService<ITenantGetterService>().Tenant.Id);
            Assert.Empty(app.Services.GetRequiredService<IdentityTestContext.RecordingJobService>().Emails);
        }
        finally { pause.Resume.TrySetResult(); }
    }

    [Fact]
    public async Task ProvisioningFailurePreventsApplicationStartup()
    {
        await using WebApplication app = BuildApp(rejectDefaultPassword: true);
        await AddRegistryAsync(app);

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.StartAsync());

        Assert.False(app.Lifetime.ApplicationStarted.IsCancellationRequested);
    }

    [Theory]
    [InlineData("root")]
    [InlineData("blue")]
    public async Task AnonymousRequestsCannotReseedRootOrHeaderSelectedTenant(string tenantId)
    {
        await using WebApplication app = BuildApp();
        await AddRegistryAsync(app);
        await app.StartAsync();
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        SetTenant(scope.ServiceProvider, tenantId);
        await scope.ServiceProvider.GetRequiredService<DataSeedService>().SeedAsync();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        ApplicationRoleClaim revoked = await db.RoleClaims.FirstAsync();
        db.RoleClaims.Remove(revoked);
        await db.SaveChangesAsync();
        int remaining = await db.RoleClaims.CountAsync();

        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        client.DefaultRequestHeaders.Add("x-tenant-identifier", tenantId);
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/tenants/seed-data", new { });

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            $"The removed seed route returned {response.StatusCode}.");
        Assert.Equal(remaining, await db.RoleClaims.CountAsync());
        Assert.DoesNotContain(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>(), endpoint => endpoint.RoutePattern.RawText == "/api/tenants/seed-data");
    }

    private static WebApplication BuildApp(PauseFirstSave? pause = null, bool rejectDefaultPassword = false,
        Dictionary<string, string?>? composeSettings = null, InMemoryDatabaseRoot? store = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.Logging.ClearProviders();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(composeSettings ?? new Dictionary<string, string?>
        {
            ["Urls:RootUiUrl"] = "https://app.example.com",
            ["Urls:ApiBaseUrl"] = "https://api.example.com",
            ["ConnectionStrings:appDb"] = "Host=localhost;Database=unused-startup-test;Username=test;Password=test",
            ["TickerQBasicAuth:Username"] = "startup-test-operator",
            ["TickerQBasicAuth:Password"] = "startup-test-private-dashboard-password",
            ["SecuritySettings:JwtSettings:Key"] = "startup-test-signing-key-at-least-32-characters",
            ["Bootstrap:RootPassword"] = BootstrapPassword,
            ["Authentication:Google:ClientId"] = "test-client",
            ["Authentication:Google:ClientSecret"] = "test-secret"
        });
        // Both web hosts call this registration. Retain its actual initializer, while replacing
        // external persistence/jobs and disabling the other workers for this isolated host.
        builder.AddBackendServices();
        if (composeSettings is not null)
            builder.Services.AddUiHostServices(builder.Configuration, BlazorHostingMode.SingleHost);
        Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(IHostedService) &&
            descriptor.ImplementationType == typeof(DefaultTenantInitializer));
        foreach (ServiceDescriptor worker in builder.Services.Where(descriptor => descriptor.ServiceType == typeof(IHostedService) &&
                     descriptor.ImplementationType != typeof(DefaultTenantInitializer)).ToArray())
            builder.Services.Remove(worker);
        string database = Guid.NewGuid().ToString();
        builder.Services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
        builder.Services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
        builder.Services.RemoveAll<DbContextOptions<TenantDbContext>>();
        builder.Services.RemoveAll<IDbContextOptionsConfiguration<TenantDbContext>>();
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
        {
            if (store is null) options.UseInMemoryDatabase(database);
            else options.UseInMemoryDatabase("identities", store);
            if (pause is not null) options.AddInterceptors(pause);
        });
        builder.Services.AddDbContext<TenantDbContext>(options => options.UseInMemoryDatabase(database + "-tenants"));
        builder.Services.RemoveAll<IJobService>();
        builder.Services.AddSingleton<IdentityTestContext.RecordingJobService>();
        builder.Services.AddSingleton<IJobService>(provider => provider.GetRequiredService<IdentityTestContext.RecordingJobService>());
        if (rejectDefaultPassword)
            builder.Services.Configure<IdentityOptions>(options => options.Password.RequiredLength = 128);

        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseBackendMiddleware(builder.Configuration);
        app.MapDiscoveredRoutes();
        return app;
    }

    private static async Task AddRegistryAsync(WebApplication app)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        TenantDbContext registry = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
        await registry.Database.EnsureCreatedAsync();
        registry.Tenants.Add(new Tenant
        {
            Id = "blue", Identifier = "blue", AdminEmail = "owner@example.com",
            IsActive = true, ValidUpto = DateTime.MaxValue
        });
        await registry.SaveChangesAsync();
    }

    private static void SetTenant(IServiceProvider services, string id) =>
        services.GetRequiredService<ITenantSetterService>().SetTenant(new CurrentTenantDetails
        {
            Id = id, Identifier = id, AdminEmail = "owner@example.com", TenantLink = $"https://{id}.example.com"
        });

    private sealed class PauseFirstSave : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context is ApplicationDbContext && !Entered.Task.IsCompleted)
            {
                Entered.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
