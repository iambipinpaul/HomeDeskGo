using HomeDeskGo.Contracts.Common;
using HomeDeskGo.UI.Web.Client;
using HomeDeskGo.UI.Web.Client.Infrastructure.Http;
using HomeDeskGo.UI.Web.Client.Infrastructure.Refit;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Refit;

namespace HomeDeskGo.UI.Web.Infrastructure.Hosting;

public static class UiHostServiceRegistration
{
    public static IServiceCollection AddUiHostServices(this IServiceCollection services, IConfiguration configuration,
        BlazorHostingMode hostingMode = BlazorHostingMode.SplitHost)
    {
        services.AddSingleton(UiUrlConfiguration.Resolve(configuration, hostingMode));
        services.AddRazorComponents()
            .AddInteractiveServerComponents()
            .AddInteractiveWebAssemblyComponents();
        services.AddHttpContextAccessor();

        services.AddDistributedPostgresCache(options =>
        {
            options.ConnectionString = configuration.GetConnectionString("appDb")
                ?? throw new InvalidOperationException("Connection string 'appDb' not found");
            options.SchemaName = "public";
            options.TableName = "cache";
            options.CreateIfNotExists = true;
        });
        services.AddHybridCache();
        services.AddMemoryCache();

        services.AddSingleton<IFormFactor, FormFactorServer>();
        services.AddScoped<IAuthApiService, ServerAuthApiService>();
        services.AddSingleton<IAuthStorageService, AuthStorageServiceServer>();
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, PersistingServerAuthenticationStateProvider>()
            .AddAuthorizationCore(PermissionRegistration.RegisterPermissionClaims);

        services.AddUIServices();
        services.AddRadzenComponents();
        services.AddScoped<TenantIdentifier>();
        services.AddApiRefitClients();
        IHttpClientBuilder googleClient = services.AddRefitClient<IGoogleOAuthApi>()
            .ConfigureHttpClient(client => client.BaseAddress = new Uri("https://placeholder.local"));
        // This per-client API is experimental. Global retry defaults cannot repeat one-use OAuth consumption.
#pragma warning disable EXTEXP0001
        googleClient.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        googleClient.AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(),
                httpContextAccessor: sp.GetRequiredService<IHttpContextAccessor>()));
        return services;
    }
}
