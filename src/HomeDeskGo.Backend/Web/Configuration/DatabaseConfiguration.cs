using HomeDeskGo.Backend.Infrastructure.Jobs;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Web.Configuration;

public static class DatabaseConfiguration
{
    public static IServiceCollection AddDatabaseConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        string connectionString = configuration.GetConnectionString("appDb")
                                  ?? throw new InvalidOperationException(
                                      "Database connection string 'appDb' not found");

        // TenantDbContext (root tenant registry)
        services.AddDbContext<TenantDbContext>(opts => ConfigureDbContext(opts, connectionString));

        // BackgroundJobsContext (TickerQ operational store)
        services.AddDbContext<BackgroundJobsContext>(opts => ConfigureDbContext(opts, connectionString));

        // ApplicationDbContext (main multi-tenant context)
        services.AddDbContext<ApplicationDbContext>(opts => ConfigureDbContext(opts, connectionString));

        return services;
    }

    private static void ConfigureDbContext(DbContextOptionsBuilder opts, string connectionString)
    {
        opts.UseNpgsql(connectionString);
    }
}
