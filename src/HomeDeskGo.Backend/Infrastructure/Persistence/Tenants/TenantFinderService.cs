using HomeDeskGo.Backend.Common.Tenants;
using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Enums;
using HomeDeskGo.Contracts.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace HomeDeskGo.Backend.Infrastructure.Persistence.Tenants;

public class TenantFinderService(TenantDbContext tenantDbContext,
    TenancyMode tenancyMode = TenantSettings.DefaultMode) : ITenantFinderService
{
    public async Task<Response<Tenant>> Find(string? identifier, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(identifier) || tenancyMode == TenancyMode.Single)
        {
            return Response<Tenant>.Success(SeedDataConstants.DefaultTenant);
        }

        Tenant? tenant = await tenantDbContext.Tenants.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Identifier.ToLower() == identifier.ToLower(), cancellationToken);
        if (tenant is null)
        {
            return identifier.Equals(DefaultTenantConstants.Identifier, StringComparison.OrdinalIgnoreCase)
                ? Response<Tenant>.Success(SeedDataConstants.DefaultTenant)
                : Response<Tenant>.NotFound("Tenant not found");
        }

        if (tenant.IsActive == false)
        {
            return Response<Tenant>.BadRequest("Tenant is not active");
        }

        if (tenant.ValidUpto < DateTime.UtcNow)
        {
            return Response<Tenant>.BadRequest("Tenant validity expired");
        }

        return Response<Tenant>.Success(tenant);
    }
}
