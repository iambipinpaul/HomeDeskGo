using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Backend.Infrastructure.Persistence;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.Contracts.Common.Models;
using Mapster;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Features.Tenants.Common;

// StartAsync is awaited before the web host accepts requests in either hosting variant.
public sealed class DefaultTenantInitializer(IServiceScopeFactory scopeFactory, AppUrls urls) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        Tenant tenant = TenantSettings.TenancyMode == TenancyMode.Single
            ? SeedDataConstants.DefaultTenant
            : await scope.ServiceProvider.GetRequiredService<TenantDbContext>().Tenants.AsNoTracking()
                .SingleOrDefaultAsync(tenant => tenant.Id == SeedDataConstants.RootTenant.Id, cancellationToken)
                ?? throw new InvalidOperationException("The default tenant is missing. Apply database migrations before starting the application.");
        CurrentTenantDetails current = tenant.Adapt<CurrentTenantDetails>();
        current.TenantLink = urls.GetRootUiUri().GetLeftPart(UriPartial.Authority);
        scope.ServiceProvider.GetRequiredService<ITenantSetterService>().SetTenant(current);

        await scope.ServiceProvider.GetRequiredService<DataSeedService>().SeedAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
