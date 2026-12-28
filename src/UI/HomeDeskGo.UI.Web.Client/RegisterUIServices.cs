using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Client.Infrastructure.SignalR;
using Blazored.SessionStorage;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HomeDeskGo.UI.Web.Client;

public static class RegisterUIServices
{
    public static void AddUIServices(this IServiceCollection service)
    {
        service.AddScoped<ThemeManager>();
        service.AddScoped<SignalRService>();
        service.AddBlazoredSessionStorage();
        service.AddScoped<MenuService>();
        service.AddScoped<LayoutService>();

        service.AddScoped<IAuthenticationService, AuthenticationService>();
        service.AddScoped<AccountSecurityNavigationGuard>();
        service.AddScoped<AuthTokenService>();
        service.TryAddScoped<TokenRefreshCoordinator>();
        service.AddScoped<NotificationService>();
        service.AddScoped<ApiCallService>();
    }
}
