using HomeDeskGo.Contracts.Common.Models;

namespace HomeDeskGo.Backend.Common.Tenants;

public interface ITenantSetterService
{
    public void SetTenant(CurrentTenantDetails tenant);
}
