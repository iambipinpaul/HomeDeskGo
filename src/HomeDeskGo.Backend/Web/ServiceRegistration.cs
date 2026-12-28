using System.Reflection;
using HomeDeskGo.Backend.Common;
using HomeDeskGo.Backend.Features;

namespace HomeDeskGo.Backend.Web;

public static class ServiceRegistration
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        Assembly assembly = typeof(IScopedService).Assembly;

        // Register IScopedService implementations (legacy services with interfaces)
        var scopedServices = assembly.GetTypes()
            .Where(t => typeof(IScopedService).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
            .ToList();

        foreach (Type serviceType in scopedServices)
        {
            var interfaces = serviceType.GetInterfaces()
                .Where(i => i != typeof(IScopedService))
                .ToList();

            foreach (Type serviceInterface in interfaces)
            {
                services.AddScoped(serviceInterface, serviceType);
            }
        }

        // Register IScopedHandler implementations (VSA handlers - no interface)
        var scopedHandlers = assembly.GetTypes()
            .Where(t => typeof(IScopedHandler).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
            .ToList();

        foreach (Type handlerType in scopedHandlers)
        {
            services.AddScoped(handlerType);
        }

        return services;
    }
}
