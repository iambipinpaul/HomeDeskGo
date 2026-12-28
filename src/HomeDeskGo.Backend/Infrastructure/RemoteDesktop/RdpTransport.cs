using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using HomeDeskGo.Backend.Features.RemoteDesktop;

namespace HomeDeskGo.Backend.Infrastructure.RemoteDesktop;

internal sealed class RdpTransport
{
    private const int BufferSize = 16 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);

    public async Task<RelayOutcome> RunAsync(WebSocket browser, RdpComputer computer, CancellationToken stop)
    {
        using TcpClient target = new();
        RelayOutcome failure = RelayOutcome.TransportError;
        try
        {
            if (!await ConnectAsync(target, computer, stop))
            {
                // Preserve the original failure even if the peer does not acknowledge the close.
                failure = RelayOutcome.TargetUnavailable;
                using CancellationTokenSource close = CancellationTokenSource.CreateLinkedTokenSource(stop);
                close.CancelAfter(CloseTimeout);
                await browser.CloseAsync(WebSocketCloseStatus.InternalServerError, "Computer unavailable.", close.Token);
                return failure;
            }

            return await ForwardAsync(browser, target, stop);
        }
        catch (Exception error) when (IsTransportError(error))
        {
            return stop.IsCancellationRequested ? RelayOutcome.Canceled : failure;
        }
    }

    private static async Task<bool> ConnectAsync(TcpClient target, RdpComputer computer, CancellationToken stop)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            // Connect to the addresses inspected here, without a second DNS lookup.
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(computer.Host, timeout.Token);
            if (addresses.Length == 0 || !addresses.All(RdpComputer.IsPrivateAddress))
            {
                return false;
            }

            await target.ConnectAsync(addresses, computer.Port, timeout.Token);
            target.NoDelay = true;
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<RelayOutcome> ForwardAsync(WebSocket browser, TcpClient target, CancellationToken stop)
    {
        using CancellationTokenSource copies = CancellationTokenSource.CreateLinkedTokenSource(stop);
        NetworkStream stream = target.GetStream();
        Task<WebSocketCloseStatus> toTarget = CopyToTargetAsync(browser, stream, copies.Token);
        Task<WebSocketCloseStatus> toBrowser = CopyToBrowserAsync(stream, browser, copies.Token);
        try
        {
            Task<WebSocketCloseStatus> first = await Task.WhenAny(toTarget, toBrowser);
            WebSocketCloseStatus status;
            try
            {
                status = await first;
            }
            catch (Exception error) when (IsTransportError(error))
            {
                status = WebSocketCloseStatus.InternalServerError;
            }

            target.Dispose();
            using CancellationTokenSource close = CancellationTokenSource.CreateLinkedTokenSource(stop);
            close.CancelAfter(CloseTimeout);
            try
            {
                // A close frame is also a send. Finish the sole data sender first.
                await toBrowser.WaitAsync(close.Token);
            }
            catch (Exception error) when (IsTransportError(error) && toBrowser.IsCompleted)
            {
                // Closing TCP interrupts a pending read.
            }

            if (browser.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await browser.CloseOutputAsync(status, "Desktop connection closed.", close.Token);
                // A pending receiver owns the peer's acknowledgement.
                await toTarget.WaitAsync(close.Token);
            }

            return status switch
            {
                WebSocketCloseStatus.NormalClosure => first == toTarget ? RelayOutcome.BrowserClosed : RelayOutcome.TargetClosed,
                WebSocketCloseStatus.InvalidMessageType => RelayOutcome.InvalidMessage,
                _ => stop.IsCancellationRequested ? RelayOutcome.Canceled : RelayOutcome.TransportError
            };
        }
        finally
        {
            copies.Cancel();
            target.Dispose();
            try
            {
                await Task.WhenAll(toTarget, toBrowser);
            }
            catch (Exception error) when (IsTransportError(error))
            {
                // Both operations have finished, including the canceled sibling.
            }
        }
    }

    private static async Task<WebSocketCloseStatus> CopyToTargetAsync(WebSocket browser, NetworkStream target,
        CancellationToken stop)
    {
        byte[] buffer = new byte[BufferSize];
        while (true)
        {
            ValueWebSocketReceiveResult received = await browser.ReceiveAsync(buffer.AsMemory(), stop);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                return WebSocketCloseStatus.NormalClosure;
            }

            if (received.MessageType != WebSocketMessageType.Binary)
            {
                return WebSocketCloseStatus.InvalidMessageType;
            }

            // Fragment boundaries carry no meaning in the ordered RDP byte stream.
            await target.WriteAsync(buffer.AsMemory(0, received.Count), stop);
        }
    }

    private static async Task<WebSocketCloseStatus> CopyToBrowserAsync(NetworkStream target, WebSocket browser,
        CancellationToken stop)
    {
        byte[] buffer = new byte[BufferSize];
        while (true)
        {
            int count = await target.ReadAsync(buffer, stop);
            if (count == 0)
            {
                return WebSocketCloseStatus.NormalClosure;
            }

            await browser.SendAsync(buffer.AsMemory(0, count), WebSocketMessageType.Binary, true, stop);
        }
    }

    private static bool IsTransportError(Exception error) =>
        error is OperationCanceledException or IOException or SocketException or WebSocketException or ObjectDisposedException;
}
