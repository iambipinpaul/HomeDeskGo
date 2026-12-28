using HomeDeskGo.Backend.Errors;
using HomeDeskGo.Backend.Features.Users.Common;
using HomeDeskGo.Contracts.Common.Models;
using Mapster;

namespace HomeDeskGo.Backend.Common.Tenants;

public class CurrentTenantService : ITenantGetterService, ITenantSetterService
{
    public const string ResolvedTenantItemKey = "Krafter.ResolvedTenant";

    public CurrentTenantDetails Tenant { get; private set; } =
        SeedDataConstants.DefaultTenant.Adapt<CurrentTenantDetails>();

    public void SetTenant(CurrentTenantDetails tenant)
    {
        if (string.IsNullOrWhiteSpace(tenant.TenantLink))
        {
            throw new AppException("Tenant domain is required");
        }

        Tenant = tenant;
    }
}
