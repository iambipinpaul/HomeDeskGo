using System.Reflection;
using System.Runtime.InteropServices;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Models;

namespace HomeDeskGo.Backend.Features.AppInfo;

public sealed class GetAppInfo
{
    public sealed class Route : IRouteRegistrar
    {
        public void MapRoute(IEndpointRouteBuilder endpointRouteBuilder)
        {
            endpointRouteBuilder.MapGroup(ApiRoutes.AppInfo)
                .MapGet("/", (Handler handler) => handler.GetAppInfo());
        }
    }

    public sealed class Handler : IScopedHandler
    {
        public Response<string> GetAppInfo()
        {
            Assembly assembly = typeof(GetAppInfo).Assembly;
            string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString() ?? "unknown";
            return Response<string>.Success($"HomeDeskGo.Backend version {version}, running on {RuntimeInformation.FrameworkDescription}");
        }
    }
}
