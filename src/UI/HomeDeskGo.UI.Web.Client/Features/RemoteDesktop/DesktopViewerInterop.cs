namespace HomeDeskGo.UI.Web.Client.Features.RemoteDesktop;

internal sealed class DesktopViewerInterop(IJSRuntime js) : IAsyncDisposable
{
    private const string ModulePath = "./Features/RemoteDesktop/DesktopViewer.razor.js";
    private const string InitializeMethod = "initialize";
    private const string DisposeMethod = "dispose";
    private IJSObjectReference? module;
    private IJSObjectReference? controller;

    public async ValueTask InitializeAsync(ElementReference viewer, string computerId)
    {
        module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        controller = await module.InvokeAsync<IJSObjectReference>(InitializeMethod, viewer, computerId);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Dispose both handles even if the viewer disappears during cleanup.
            await using IJSObjectReference? imported = module;
            await using IJSObjectReference? viewer = controller;
            if (viewer is not null) await viewer.InvokeVoidAsync(DisposeMethod);
        }
        catch (Exception error) when (error is JSDisconnectedException or JSException or OperationCanceledException)
        {
            // The browser also releases the frame on pagehide.
        }
    }
}
