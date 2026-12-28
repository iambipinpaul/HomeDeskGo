using HomeDeskGo.Contracts.Contracts.RemoteDesktop;
using Refit;

namespace HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;

public interface IRemoteDesktopApi
{
    [Get("/api/rdp/computers")]
    Task<Response<IReadOnlyList<ComputerSummary>>> GetComputersAsync(CancellationToken cancellationToken = default);
}
