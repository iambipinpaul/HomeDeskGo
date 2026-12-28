using System.Text.Json;
using System.Text.Json.Serialization;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.UI.Web.Client.Features.Auth;
using HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;
using HomeDeskGo.UI.Web.Client.Features.Roles;
using HomeDeskGo.UI.Web.Client.Features.Tenants;
using HomeDeskGo.UI.Web.Client.Features.Users;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Client.Infrastructure.Http;
using Refit;
using Microsoft.AspNetCore.Http;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Refit;

public static class RefitServiceExtensions
{
    public static IServiceCollection AddApiRefitClients(this IServiceCollection services)
    {
        // Register auth handler
        services.AddTransient<RefitAuthHandler>();

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        options.Converters.Add(new JsonNumberEnumConverter<EntityKind>());
        options.Converters.Add(new UiDateTimeJsonConverter(localizeResponses: OperatingSystem.IsBrowser()));
        var refitSettings = new RefitSettings { ContentSerializer = new SystemTextJsonContentSerializer(options) };

        // Placeholder URL - will be rewritten by RefitTenantHandler at runtime
        const string placeholderUrl = "https://placeholder.local";

        // Each WebAssembly app selects its own HttpOnly cookie, even when two tabs start together.
        string? passkeyTab = OperatingSystem.IsBrowser() ? Guid.NewGuid().ToString("N") : null;
        void ConfigurePasskeyClient(HttpClient client)
        {
            client.BaseAddress = new Uri(placeholderUrl);
            if (passkeyTab is not null)
                client.DefaultRequestHeaders.Add("X-Krafter-Passkey-Tab", passkeyTab);
        }

        // Register IAuthApi pointing to BFF (for cookie-based token management)
        // URL is rewritten by RefitTenantHandler to clientBaseAddress
        services.AddRefitClient<IAuthApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), true, sp.GetService<IHttpContextAccessor>()));

        services.AddRefitClient<IInitialEnrollmentApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), true, sp.GetService<IHttpContextAccessor>()));

        services.AddRefitClient<ITwoFactorApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), true, sp.GetService<IHttpContextAccessor>()))
            .AddHttpMessageHandler<RefitAuthHandler>();

        services.AddRefitClient<IPasskeyApi>(refitSettings)
            .ConfigureHttpClient(ConfigurePasskeyClient)
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), true, sp.GetService<IHttpContextAccessor>()))
            .AddHttpMessageHandler<RefitAuthHandler>();

        services.AddRefitClient<IPasskeyLoginApi>(refitSettings)
            .ConfigureHttpClient(ConfigurePasskeyClient)
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), true, sp.GetService<IHttpContextAccessor>()));

        // Register authenticated API clients pointing to HomeDeskGo.Backend directly
        // URL is rewritten by RefitTenantHandler to tenant-specific backendUrl
        services.AddRefitClient<IRemoteDesktopApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), false, sp.GetService<IHttpContextAccessor>()))
            .AddHttpMessageHandler<RefitAuthHandler>();

        services.AddRefitClient<IUsersApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), false, sp.GetService<IHttpContextAccessor>()))
            .AddHttpMessageHandler<RefitAuthHandler>();

        services.AddRefitClient<IRolesApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), false, sp.GetService<IHttpContextAccessor>()))
            .AddHttpMessageHandler<RefitAuthHandler>();

        services.AddRefitClient<ITenantsApi>(refitSettings)
            .ConfigureHttpClient(c => c.BaseAddress = new Uri(placeholderUrl))
            .AddHttpMessageHandler(sp => new RefitTenantHandler(sp.GetRequiredService<TenantIdentifier>(), false, sp.GetService<IHttpContextAccessor>()))
            .AddHttpMessageHandler<RefitAuthHandler>();

        return services;
    }
}
