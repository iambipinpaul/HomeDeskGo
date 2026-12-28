using HomeDeskGo.Contracts.Contracts.RemoteDesktop;
using HomeDeskGo.UI.Web.Client.Common.Models;

namespace HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;

public partial class Computers(ApiCallService api, IRemoteDesktopApi desktops, NavigationManager navigation)
{
    private Response<IReadOnlyList<ComputerSummary>>? computers;

    protected override async Task OnInitializedAsync()
    {
        LocalAppState.CurrentPageTitle = "Computers";
        if (RendererInfo.IsInteractive)
            await LoadAsync();
    }

    private void ReloadPage() => navigation.Refresh(forceReload: true);

    protected async Task LoadAsync()
    {
        computers = null;
        computers = await api.CallAsync(() => desktops.GetComputersAsync(), showErrorNotification: false);
    }
}
