using HomeDeskGo.Contracts.Common.Models;

namespace HomeDeskGo.Backend.Common.Tenants;

public interface ITenantGetterService
{
    public CurrentTenantDetails Tenant { get; }
}
