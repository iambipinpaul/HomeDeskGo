using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using HomeDeskGo.Backend.Features.RemoteDesktop;

namespace HomeDeskGo.Tests.RemoteDesktop;

public sealed class RelayTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("invalid signature")]
    [InlineData("wrong issuer")]
    [InlineData("wrong audience")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("unavailable account")]
    [InlineData("missing session")]
    [InlineData("query token only")]
    public async Task UnauthenticatedUpgradesNeverReachEitherComputer(string scenario)
    {
        await using var host = await RelayHost.StartAsync();
        string? token = scenario switch
        {
            "missing" or "query token only" => null,
            "malformed" => "invalid",
            "invalid signature" => host.IssueToken(signingKey: new string('x', 64)),
            "wrong issuer" => host.IssueToken(issuer: "other"),
            "wrong audience" => host.IssueToken(audience: "other"),
            "expired" => host.IssueToken(expires: DateTime.UtcNow.AddMinutes(-1)),
            "future" => host.IssueToken(notBefore: DateTime.UtcNow.AddMinutes(1)),
            "unavailable account" => host.IssueToken(user: "unavailable"),
            "missing session" => host.IssueToken(includeSessionId: false),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        using var browser = RelayHost.Browser(token);
        Uri uri = scenario == "query token only"
            ? host.SocketUri($"pcId=desk&access_token={host.IssueToken()}")
            : host.SocketUri();
        await AssertRejectedAsync(host, browser, uri, HttpStatusCode.Unauthorized);
        await host.AssertOutcomeAsync(RelayOutcome.Unauthenticated);
    }

    [Fact]
    public async Task AuthenticatedMemberWithoutDesktopAccessCannotOpenTheRelay()
    {
        await using var host = await RelayHost.StartAsync();
        using var browser = RelayHost.Browser(host.IssueToken(user: "basic"));
        await AssertRejectedAsync(host, browser, host.SocketUri(), HttpStatusCode.Forbidden);
        await host.AssertOutcomeAsync(RelayOutcome.Forbidden);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("http://portal.example.test")]
    [InlineData("https://portal.example.test:8443")]
    [InlineData("https://portal.example.test.other.test")]
    public async Task RequiresTheConfiguredHttpsOrigin(string? origin)
    {
        await using var host = await RelayHost.StartAsync();
        using var browser = RelayHost.Browser(host.IssueToken(), origin);
        await AssertRejectedAsync(host, browser, host.SocketUri(), HttpStatusCode.Forbidden);
        await host.AssertOutcomeAsync(RelayOutcome.Forbidden);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("base64")]
    [InlineData("Binary")]
    public async Task RequiresTheBinarySubprotocol(string? protocol)
    {
        await using var host = await RelayHost.StartAsync();
        using var browser = RelayHost.Browser(host.IssueToken(), protocol: protocol);
        await AssertRejectedAsync(host, browser, host.SocketUri(), HttpStatusCode.BadRequest);
        await host.AssertOutcomeAsync(RelayOutcome.InvalidHandshake);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pcId=")]
    [InlineData("pcId=unknown")]
    [InlineData("pcId=desk&pcId=laptop")]
    [InlineData("pcId=desk&host=127.0.0.1")]
    [InlineData("pcId=desk&port=3389")]
    [InlineData("pcId=desk&access_token=ignored")]
    public async Task AcceptsOnlyOneConfiguredIdAndNoDestinationOverrides(string query)
    {
        await using var host = await RelayHost.StartAsync();
        using var browser = RelayHost.Browser(host.IssueToken());
        await AssertRejectedAsync(host, browser, host.SocketUri(query), HttpStatusCode.BadRequest);
        await host.AssertOutcomeAsync(RelayOutcome.InvalidComputer);
    }

    [Fact]
    public async Task HostAndPortCannotRedirectTheSelectedComputerToAnotherListener()
    {
        await using var host = await RelayHost.StartAsync();
        using var browser = RelayHost.Browser(host.IssueToken());
        var laptop = (IPEndPoint)host.Laptop.LocalEndpoint;
        Uri uri = host.SocketUri($"pcId=desk&host={laptop.Address}&port={laptop.Port}");

        await AssertRejectedAsync(host, browser, uri, HttpStatusCode.BadRequest);
        await host.AssertOutcomeAsync(RelayOutcome.InvalidComputer);
    }

    [Fact]
    public async Task RateLimitsRepeatedAttemptsAcrossLoginsForTheSameUser()
    {
        await using var host = await RelayHost.StartAsync();
        for (int i = 0; i < 30; i++)
        {
            using var browser = RelayHost.Browser(host.IssueToken());
            await AssertRejectedAsync(host, browser, host.SocketUri("pcId=unknown"), HttpStatusCode.BadRequest);
            await host.AssertOutcomeAsync(RelayOutcome.InvalidComputer);
        }
        using var limited = RelayHost.Browser(host.IssueToken());
        await AssertRejectedAsync(host, limited, host.SocketUri(), HttpStatusCode.TooManyRequests);
        await host.AssertOutcomeAsync(RelayOutcome.Throttled);
    }

    [Fact]
    public async Task StreamsBinaryFragmentsInBothDirectionsAndReleasesOnlyTheSelectedComputer()
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        using var browser = RelayHost.Browser(host.IssueToken());
        await browser.ConnectAsync(host.SocketUri("pcId=laptop"), timeout.Token);
        Assert.Equal("binary", browser.SubProtocol);
        using var laptop = await host.Laptop.AcceptTcpClientAsync(timeout.Token);
        NetworkStream stream = laptop.GetStream();

        byte[] request = new byte[173_119];
        byte[] response = new byte[201_017];
        new Random(42).NextBytes(request);
        new Random(73).NextBytes(response);
        byte[] atComputer = new byte[request.Length];
        byte[] atBrowser = new byte[response.Length];

        // Both directions must make progress before the first WebSocket message is complete.
        await browser.SendAsync(request.AsMemory(0, 7), WebSocketMessageType.Binary, false, timeout.Token);
        await stream.ReadExactlyAsync(atComputer.AsMemory(0, 7), timeout.Token);
        await stream.WriteAsync(response.AsMemory(0, 1), timeout.Token);
        await ReceiveBinaryAsync(browser, atBrowser.AsMemory(0, 1), timeout.Token);

        await Task.WhenAll(
            stream.ReadExactlyAsync(atComputer.AsMemory(7), timeout.Token).AsTask(),
            ReceiveBinaryAsync(browser, atBrowser.AsMemory(1), timeout.Token),
            stream.WriteAsync(response.AsMemory(1), timeout.Token).AsTask(),
            SendRemainingMessagesAsync());
        Assert.Equal(request, atComputer);
        Assert.Equal(response, atBrowser);

        await browser.CloseAsync(WebSocketCloseStatus.NormalClosure, "synthetic private detail", timeout.Token);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], timeout.Token));
        Assert.False(host.Desk.Pending());
        await host.AssertOutcomeAsync(RelayOutcome.BrowserClosed);

        async Task SendRemainingMessagesAsync()
        {
            await browser.SendAsync(request.AsMemory(7, 100_000), WebSocketMessageType.Binary, false, timeout.Token);
            await browser.SendAsync(request.AsMemory(100_007, 1), WebSocketMessageType.Binary, true, timeout.Token);
            await browser.SendAsync(request.AsMemory(100_008), WebSocketMessageType.Binary, true, timeout.Token);
        }
    }

    [Fact]
    public async Task TcpEofClosesTheBrowserNormally()
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        using var browser = RelayHost.Browser(host.IssueToken());
        await browser.ConnectAsync(host.SocketUri(), timeout.Token);
        using var desk = await host.Desk.AcceptTcpClientAsync(timeout.Token);
        NetworkStream stream = desk.GetStream();
        desk.Client.Shutdown(SocketShutdown.Send);

        await AssertServerCloseAsync(browser, WebSocketCloseStatus.NormalClosure, timeout.Token);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], timeout.Token));
        await host.AssertOutcomeAsync(RelayOutcome.TargetClosed);
    }

    [Fact]
    public async Task TextIsRejectedWithoutForwardingAnyBytes()
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        using var browser = RelayHost.Browser(host.IssueToken());
        await browser.ConnectAsync(host.SocketUri(), timeout.Token);
        using var desk = await host.Desk.AcceptTcpClientAsync(timeout.Token);

        await browser.SendAsync("test"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
        await AssertServerCloseAsync(browser, WebSocketCloseStatus.InvalidMessageType, timeout.Token);
        Assert.Equal(0, await desk.GetStream().ReadAsync(new byte[1], timeout.Token));
        await host.AssertOutcomeAsync(RelayOutcome.InvalidMessage);
    }

    [Fact]
    public async Task RefusedTcpConnectionClosesTheBrowserWithoutLeakingTheDestination()
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        using var browser = RelayHost.Browser(host.IssueToken());
        EndPoint address = host.Desk.LocalEndpoint;
        host.Desk.Stop();
        using var reservedPort = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        reservedPort.Bind(address);

        await browser.ConnectAsync(host.SocketUri(), timeout.Token);
        await AssertServerCloseAsync(browser, WebSocketCloseStatus.InternalServerError, timeout.Token);
        Assert.Equal("Computer unavailable.", browser.CloseStatusDescription);
        Assert.False(host.Laptop.Pending());
        await host.AssertOutcomeAsync(RelayOutcome.TargetUnavailable);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApplicationShutdownOrBrowserAbortReleasesTcp(bool shutdown)
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        using var browser = RelayHost.Browser(host.IssueToken());
        await browser.ConnectAsync(host.SocketUri(), timeout.Token);
        using var desk = await host.Desk.AcceptTcpClientAsync(timeout.Token);

        if (shutdown)
        {
            await host.StopAsync(timeout.Token);
            await host.AssertOutcomeAsync(RelayOutcome.Canceled);
        }
        else
        {
            browser.Abort();
        }
        Assert.Equal(0, await desk.GetStream().ReadAsync(new byte[1], timeout.Token));
    }

    [Fact]
    public async Task LogoutClosesThatLoginAndRejectsReplayWhileAnotherDeviceKeepsWorking()
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        string firstLogin = host.IssueToken();
        using var first = RelayHost.Browser(firstLogin);
        await first.ConnectAsync(host.SocketUri(), timeout.Token);
        using var desk = await host.Desk.AcceptTcpClientAsync(timeout.Token);
        using var second = RelayHost.Browser(host.IssueToken());
        await second.ConnectAsync(host.SocketUri("pcId=laptop"), timeout.Token);
        using var laptop = await host.Laptop.AcceptTcpClientAsync(timeout.Token);

        await host.LogoutAsync(firstLogin, timeout.Token);
        Assert.Equal(0, await desk.GetStream().ReadAsync(new byte[1], timeout.Token));
        await host.AssertOutcomeAsync(RelayOutcome.Canceled);
        using var replay = RelayHost.Browser(firstLogin);
        await AssertRejectedAsync(host, replay, host.SocketUri(), HttpStatusCode.Unauthorized);
        await AssertStillConnectedAsync(second, laptop, timeout.Token);
    }

    [Fact]
    public async Task ExpiryBlocksReconnectButDoesNotInterruptAnAlreadyAuthorizedStream()
    {
        await using var host = await RelayHost.StartAsync();
        using var timeout = new CancellationTokenSource(Timeout);
        DateTime expires = DateTime.UtcNow.AddSeconds(4);
        string token = host.IssueToken(expires: expires);
        using var first = RelayHost.Browser(token);
        await first.ConnectAsync(host.SocketUri(), timeout.Token);
        using var desk = await host.Desk.AcceptTcpClientAsync(timeout.Token);

        TimeSpan remaining = expires - DateTime.UtcNow;
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining, timeout.Token);
        }
        using var reconnect = RelayHost.Browser(token);
        await AssertRejectedAsync(host, reconnect, host.SocketUri(), HttpStatusCode.Unauthorized);
        await AssertStillConnectedAsync(first, desk, timeout.Token);
    }

    private static async Task ReceiveBinaryAsync(ClientWebSocket browser, Memory<byte> remaining, CancellationToken token)
    {
        while (!remaining.IsEmpty)
        {
            var result = await browser.ReceiveAsync(remaining, token);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            Assert.True(result.Count > 0);
            remaining = remaining[result.Count..];
        }
    }

    private static async Task AssertStillConnectedAsync(ClientWebSocket browser, TcpClient computer,
        CancellationToken token)
    {
        byte[] message = [0, 3, 255];
        await browser.SendAsync(message.AsMemory(), WebSocketMessageType.Binary, true, token);
        byte[] received = new byte[message.Length];
        await computer.GetStream().ReadExactlyAsync(received, token);
        Assert.Equal(message, received);
        await browser.CloseAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }

    private static async Task AssertRejectedAsync(RelayHost host, ClientWebSocket browser, Uri uri, HttpStatusCode expected)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        await Assert.ThrowsAsync<WebSocketException>(() => browser.ConnectAsync(uri, timeout.Token));
        Assert.Equal(expected, browser.HttpStatusCode);
        Assert.False(host.Desk.Pending());
        Assert.False(host.Laptop.Pending());
    }

    private static async Task AssertServerCloseAsync(ClientWebSocket browser, WebSocketCloseStatus expected,
        CancellationToken token)
    {
        var result = await browser.ReceiveAsync(new byte[1].AsMemory(), token);
        Assert.Equal(WebSocketMessageType.Close, result.MessageType);
        Assert.Equal(expected, browser.CloseStatus);
        await browser.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, token);
    }
}
