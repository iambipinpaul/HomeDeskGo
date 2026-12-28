using HomeDeskGo.Aspire.ServiceDefaults;
using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Backend.Web.Authentication;
using HomeDeskGo.Backend.Web.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HomeDeskGo.Backend.Migrator;

public static class MigrationHost
{
    public static async Task<int> MigrateAsync(string[] args,
        Func<ApplicationDbContext, CancellationToken, Task>? afterMigration = null)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

        builder.AddServiceDefaults();
        builder.Services.AddTransient<ApiDbInitializer>();
        builder.Services.AddDatabaseConfiguration(builder.Configuration);
        builder.Services.AddCurrentUserServices();
        builder.Services.AddTenantServices();

        using IHost app = builder.Build();
        return await RunAsync(app, async cancellationToken =>
        {
            await app.Services.GetRequiredService<ApiDbInitializer>().InitializeAsync(cancellationToken);
            if (afterMigration is null) return;

            await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
            await afterMigration(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), cancellationToken);
        });
    }

    // A canceled migration is incomplete, so it must not release an orchestrator's
    // success gate. Successful completion remains zero even if shutdown follows.
    public static async Task<int> RunAsync(IHost host, Func<CancellationToken, Task> initializeAsync)
    {
        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(MigrationHost));
        IHostApplicationLifetime lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        try
        {
            await host.StartAsync();
            await initializeAsync(lifetime.ApplicationStopping);
            return 0;
        }
        catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested)
        {
            logger.LogInformation("Database migration canceled by shutdown before completion.");
            return 2;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Database migration failed.");
            return 1;
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }
}
