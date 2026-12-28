using HomeDeskGo.Backend.Web;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Contracts.RemoteDesktop;

namespace HomeDeskGo.Backend.Features.RemoteDesktop;

public static class GetComputers
{
    public static IServiceCollection AddComputerCatalog(this IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton(new ComputerCatalog(configuration));

    internal sealed class Handler(ComputerCatalog catalog) : IScopedHandler
    {
        // The picker always displays the complete configured list of public summaries.
        public Response<IReadOnlyList<ComputerSummary>> Get() =>
            Response<IReadOnlyList<ComputerSummary>>.Success(catalog.Computers);
    }

    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet(ApiRoutes.RdpComputers, (Handler handler, HttpResponse response) =>
            {
                response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(handler.Get());
            }).MustHavePermission(PermissionAction.Connect, PermissionResource.RemoteDesktop);
        }
    }
}
