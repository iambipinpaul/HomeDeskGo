using HomeDeskGo.Backend.Common.Auth;
using HomeDeskGo.Backend.Features.Auth;
using HomeDeskGo.Backend.Features.Roles.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Backend.Web.Configuration;
using HomeDeskGo.Backend.Web.Middleware;
using HomeDeskGo.Contracts.Common.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace HomeDeskGo.Backend.Web.Authentication;

public static class AuthenticationRegistration
{
    internal static IServiceCollection AddJwtAuth(this IServiceCollection services)
    {
        services.AddOptions<JwtSettings>()
            .BindConfiguration($"SecuritySettings:{nameof(JwtSettings)}")
            .ValidateDataAnnotations()
            .Validate<IHostEnvironment>((settings, environment) =>
                    environment.IsDevelopment() || settings.HasPrivateSigningKey(),
                "Configure a private SecuritySettings:JwtSettings:Key of at least 32 UTF-8 bytes outside Development; the public example key is not allowed.")
            .ValidateOnStart();

        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureJwtBearerOptions>();

        return services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer()
            .Services;
    }

    public static IServiceCollection AddCurrentUserServices(this IServiceCollection services)
    {
        services
            .AddScoped<CurrentUserMiddleware>()
            .AddScoped<ICurrentUser, CurrentUser>()
            .AddScoped(sp => (ICurrentUserInitializer)sp.GetRequiredService<ICurrentUser>());

        return services;
    }

    public static IServiceCollection AddAuthServices(this IServiceCollection services, IConfiguration config)
    {
        services
            .AddCurrentUserServices()
            .AddPermissions()
            .AddIdentity<ApplicationUser, ApplicationRole>(options =>
            {
                options.Password.RequiredLength = 6;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(1));
        services.AddOptions<SecuritySettings>()
            .Bind(config.GetSection(nameof(SecuritySettings)))
            .Validate<IHostEnvironment>((settings, environment) => settings.RequireTwoFactor || environment.IsDevelopment(),
                "HomeDesk Go requires two-factor authentication outside Development.")
            .ValidateOnStart();
        services.AddScoped<RolePermissionService>();
        IHttpClientBuilder googleClient = services.AddHttpClient<ExternalAuth.GoogleAuthClient>(client =>
        {
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        // Authorization codes are one-use. A retry after a lost response cannot repeat the exchange safely.
#pragma warning disable EXTEXP0001
        googleClient.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        return services.AddJwtAuth();
    }

    private static IServiceCollection AddPermissions(this IServiceCollection services)
    {
        return services
            .AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>()
            .AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
    }
}
