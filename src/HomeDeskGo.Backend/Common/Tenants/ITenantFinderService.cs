using HomeDeskGo.Backend.Features.Tenants.Common;
using HomeDeskGo.Contracts.Common.Models;

namespace HomeDeskGo.Backend.Common.Tenants;

public interface ITenantFinderService
{
    public Task<Response<Tenant>> Find(string? identifier, CancellationToken cancellationToken = default);
}
