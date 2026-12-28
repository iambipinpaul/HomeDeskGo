using HomeDeskGo.Backend.Features.Auth.Common;
using Microsoft.AspNetCore.SignalR;

namespace HomeDeskGo.Backend.Infrastructure.Realtime;

public static class RealtimeServiceRegistration
{
    public static IServiceCollection AddRealtimeServices(this IServiceCollection services)
    {
        services.AddSignalR()
            .AddHubOptions<RealtimeHub>(options => options.AddFilter<SessionHubFilter>());
        return services;
    }
}
