using HomeDeskGo.Contracts.Contracts.RemoteDesktop;

namespace HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;

public partial class DesktopViewer(IJSRuntime js) : IAsyncDisposable
{
    private DesktopViewerInterop? interop;
    private ElementReference viewer;
    private bool disposed;
    private bool initializationFailed;

    [Parameter, EditorRequired]
    public ComputerSummary Computer { get; set; } = default!;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;

        var instance = new DesktopViewerInterop(js);
        try
        {
            await instance.InitializeAsync(viewer, Computer.Id);
            if (!disposed) interop = instance;
        }
        catch (JSDisconnectedException)
        {
            // Navigation can close the circuit during the module import.
        }
        catch (JSException)
        {
            if (disposed) return;
            initializationFailed = true;
            StateHasChanged();
        }
        finally
        {
            if (interop is null) await instance.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        if (interop is not null) await interop.DisposeAsync();
    }
}
