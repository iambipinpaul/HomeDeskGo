using HomeDeskGo.UI.Web.Client.Infrastructure.SignalR;
using Radzen.Blazor.Rendering;

namespace HomeDeskGo.UI.Web.Client.Common.Components.Layout;

public partial class Notifications(SignalRService signalRService) : IDisposable
{
    private RadzenButton button = null!;
    private Popup popup = null!;
    private readonly List<string> _messages = new();

    protected override void OnInitialized() => signalRService.MessageReceived += OnMessageReceived;

    private void OnMessageReceived(string user, string message)
    {
        string encodedMsg = $"{user}: {message}";
        _messages.Add(encodedMsg);
        InvokeAsync(StateHasChanged);
    }

    public void Dispose() => signalRService.MessageReceived -= OnMessageReceived;
}
