using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using HomeDeskGo.Backend.Features.RemoteDesktop;
using HomeDeskGo.Backend.Infrastructure.RemoteDesktop;
using HomeDeskGo.Backend.Web.Authentication;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.UI.Web.Client.Common.Constants;
using HomeDeskGo.UI.Web.Client.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HomeDeskGo.Tests.RemoteDesktop;

// Two real TCP targets and the production WebSocket endpoint. Only the account lookup
// and the trigger for a completed sign-out are local substitutes for the identity database.
internal sealed class RelayHost : IAsyncDisposable
{
    public const string Origin = "https://portal.example.test";
    private readonly WebApplication _app;
    private readonly RelayLogger _audit = new();
    private readonly JwtSettings _settings = new()
    {
        Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)),
        TokenExpirationInMinutes = 10
    };

    public TcpListener Desk { get; } = new(IPAddress.Loopback, 0);
    public TcpListener Laptop { get; } = new(IPAddress.Loopback, 0);

    private RelayHost()
    {
        Desk.Start();
        Laptop.Start();
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ILogger<RdpTransport>>(_audit);
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Rdp:Computers:0:Id"] = "desk",
            ["Rdp:Computers:0:Name"] = "Desk",
            ["Rdp:Computers:0:Host"] = "127.0.0.1",
            ["Rdp:Computers:0:Port"] = ((IPEndPoint)Desk.LocalEndpoint).Port.ToString(),
            ["Rdp:Computers:1:Id"] = "laptop",
            ["Rdp:Computers:1:Name"] = "Laptop",
            ["Rdp:Computers:1:Host"] = "127.0.0.1",
            ["Rdp:Computers:1:Port"] = ((IPEndPoint)Laptop.LocalEndpoint).Port.ToString()
        });

        builder.Services.AddHttpContextAccessor();
        builder.Services.AddHybridCache();
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddScoped<IAuthStorageService, AuthStorageServiceServer>();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            new ConfigureJwtBearerOptions(Options.Create(_settings)).Configure(JwtBearerDefaults.AuthenticationScheme, options);
            options.Events = new BlazorJwtBearerEvents(BlazorHostingMode.SingleHost,
                async context => context.Principal is not null &&
                    !await context.HttpContext.RequestServices.GetRequiredService<DesktopSessions>().IsSignedOutAsync(context.Principal) &&
                    context.Principal.FindFirstValue(ClaimTypes.NameIdentifier) is "member" or "basic");
        });
        // Simulate two active accounts, only one of which has desktop access.
        builder.Services.AddAuthorization(options => options.AddPolicy(
            PermissionDefinition.NameFor(PermissionAction.Connect, PermissionResource.RemoteDesktop),
            policy => policy.RequireAuthenticatedUser().RequireClaim(ClaimTypes.NameIdentifier, "member")));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(Options.Create(_settings));
        builder.Services.AddSingleton(new AppUrls { RootUiUrl = Origin });
        builder.Services.AddComputerCatalog(builder.Configuration);
        builder.Services.AddDesktopRelay();

        _app = builder.Build();
        _app.Urls.Add("http://127.0.0.1:0");
        // Simulate the trusted TLS terminator on this loopback-only listener.
        _app.Use((context, next) =>
        {
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("portal.example.test");
            return next(context);
        });
        _app.UseWebSockets();
        _app.UseDesktopRelayAudit();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseRateLimiter();
        _app.MapDesktopRelay();
        _app.MapPost("/test/logout", async (ClaimsPrincipal user, DesktopSessions sessions) =>
        {
            await sessions.SignOutAsync(user);
            return Results.NoContent();
        }).RequireAuthorization();
    }

    public static async Task<RelayHost> StartAsync()
    {
        var host = new RelayHost();
        await host._app.StartAsync();
        return host;
    }

    public Uri SocketUri(string query = "pcId=desk") => new UriBuilder(_app.Urls.Single())
    {
        Scheme = "ws",
        Path = "/api/rdp/ws",
        Query = query
    }.Uri;

    public string IssueToken(string user = "member", DateTime? expires = null, string? issuer = null,
        string? audience = null, string? signingKey = null, DateTime? notBefore = null, bool includeSessionId = true)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? _settings.Key));
        List<Claim> claims =
        [
            new Claim(ClaimTypes.NameIdentifier, user),
            new Claim(AppClaimTypes.TenantId, "test")
        ];
        if (includeSessionId)
        {
            claims.Add(new Claim(AppClaimTypes.SessionId, Guid.NewGuid().ToString("N")));
        }
        var token = new JwtSecurityToken(
            issuer: issuer ?? _settings.Issuer,
            audience: audience ?? _settings.Audience,
            claims: claims,
            notBefore: notBefore,
            expires: expires ?? DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static ClientWebSocket Browser(string? token, string? origin = Origin, string? protocol = "binary")
    {
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        if (origin is not null)
        {
            socket.Options.SetRequestHeader("Origin", origin);
        }
        if (protocol is not null)
        {
            socket.Options.AddSubProtocol(protocol);
        }
        if (token is not null)
        {
            socket.Options.SetRequestHeader("Cookie", PortalCookies(token));
        }
        return socket;
    }

    public async Task LogoutAsync(string token, CancellationToken cancellationToken)
    {
        using var client = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("Cookie", PortalCookies(token));
        using var response = await client.PostAsync("/test/logout", null, cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public Task StopAsync(CancellationToken token) => _app.StopAsync(token);

    public async Task AssertOutcomeAsync(RelayOutcome expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var entry = await _audit.Entries.Reader.ReadAsync(timeout.Token);
        Assert.Null(entry.Error);
        Assert.Equal(expected, entry.Fields["Outcome"]);
        string id = Assert.IsType<string>(entry.Fields["RequestId"]);
        Assert.False(string.IsNullOrWhiteSpace(id));
        // An exact allowlist catches extra fields, free text and exception details.
        Assert.Equal(3, entry.Fields.Count);
        Assert.Equal("Desktop relay {RequestId} ended with {Outcome}", entry.Fields["{OriginalFormat}"]);
        Assert.Equal($"Desktop relay {id} ended with {expected}", entry.Message);
        Assert.False(_audit.Entries.Reader.TryPeek(out _));
    }

    private sealed class RelayLogger : ILogger<RdpTransport>
    {
        public Channel<(Dictionary<string, object?> Fields, string Message, Exception? Error)> Entries { get; } =
            Channel.CreateUnbounded<(Dictionary<string, object?>, string, Exception?)>();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = state as IEnumerable<KeyValuePair<string, object?>>;
            Entries.Writer.TryWrite((fields?.ToDictionary() ?? [], formatter(state, exception), exception));
        }
    }

    private static string PortalCookies(string token)
    {
        var reader = new JwtSecurityTokenHandler();
        if (!reader.CanReadToken(token) ||
            reader.ReadJwtToken(token).Claims.SingleOrDefault(c => c.Type == AppClaimTypes.SessionId)?.Value is not { } session)
        {
            return $"{StorageConstants.Local.AuthToken}={token}";
        }
        return $"krafterSession={session}; {StorageConstants.Local.AuthToken}.{session}={token}";
    }

    public async ValueTask DisposeAsync()
    {
        Desk.Dispose();
        Laptop.Dispose();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await _app.StopAsync(timeout.Token);
        await _app.DisposeAsync();
    }
}
