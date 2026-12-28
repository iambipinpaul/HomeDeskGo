using System.Net.WebSockets;
using System.Security.Claims;
using System.Threading.RateLimiting;
using HomeDeskGo.Backend.Infrastructure.RemoteDesktop;
using HomeDeskGo.Backend.Web.Authorization;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Auth.Permissions;
using HomeDeskGo.Contracts.Common.Models;
using Microsoft.AspNetCore.RateLimiting;

namespace HomeDeskGo.Backend.Features.RemoteDesktop;

internal enum RelayOutcome
{
    Unauthenticated, Forbidden, Throttled, InvalidHandshake, InvalidComputer, Unavailable,
    TargetUnavailable, BrowserClosed, TargetClosed, InvalidMessage, Canceled, TransportError
}

public static class RelayEndpoint
{
    private const string ConnectPolicy = "desktop-connect";
    private const string SubProtocol = "binary";
    private const string RelayPath = $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.RdpWebSocket}";

    public static IServiceCollection AddDesktopRelay(this IServiceCollection services)
    {
        services.AddSingleton<DesktopSessions>();
        services.AddSingleton<RdpTransport>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(ConnectPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
        });
        return services;
    }

    public static IApplicationBuilder UseDesktopRelayAudit(this IApplicationBuilder app)
    {
        var logger = app.ApplicationServices.GetRequiredService<ILogger<RdpTransport>>();
        // Wrap authorization and throttling too. Log one fixed outcome, never request or socket data.
        return app.UseWhen(context => context.Request.Path.StartsWithSegments(RelayPath), branch =>
            branch.Use(async (context, next) =>
            {
                try
                {
                    await next(context);
                }
                finally
                {
                    RelayOutcome outcome = context.Items[typeof(RelayOutcome)] is RelayOutcome result
                        ? result : context.Response.StatusCode switch
                        {
                            StatusCodes.Status401Unauthorized => RelayOutcome.Unauthenticated,
                            StatusCodes.Status403Forbidden => RelayOutcome.Forbidden,
                            StatusCodes.Status429TooManyRequests => RelayOutcome.Throttled,
                            StatusCodes.Status400BadRequest => RelayOutcome.InvalidHandshake,
                            _ when context.RequestAborted.IsCancellationRequested => RelayOutcome.Canceled,
                            _ => RelayOutcome.Unavailable
                        };
                    LogLevel level = outcome is RelayOutcome.BrowserClosed or RelayOutcome.TargetClosed or RelayOutcome.Canceled
                        ? LogLevel.Information : LogLevel.Warning;
                    logger.Log(level, "Desktop relay {RequestId} ended with {Outcome}", context.TraceIdentifier, outcome);
                }
            }));
    }

    public static void MapDesktopRelay(this IEndpointRouteBuilder endpoints)
    {
        // HTTP/2 WebSockets use extended CONNECT instead of an HTTP/1.1 GET upgrade.
        endpoints.MapMethods(RelayPath, [HttpMethods.Get, HttpMethods.Connect], HandleAsync)
            .MustHavePermission(PermissionAction.Connect, PermissionResource.RemoteDesktop)
            .RequireRateLimiting(ConnectPolicy)
            .ExcludeFromDescription();
    }

    private static async Task<IResult> HandleAsync(HttpContext context, AppUrls urls, ComputerCatalog catalog,
        DesktopSessions sessions, RdpTransport transport, IHostApplicationLifetime lifetime)
    {
        HttpRequest request = context.Request;
        if (!IsTrustedOrigin(request, urls.GetRootUiUri()))
        {
            return Deny(Response.Forbidden("The desktop origin is not allowed."));
        }

        if (!context.WebSockets.IsWebSocketRequest ||
            !context.WebSockets.WebSocketRequestedProtocols.Contains(SubProtocol, StringComparer.Ordinal))
        {
            return Deny(Response.BadRequest("A binary WebSocket connection is required."));
        }

        if (request.Query.Count != 1 || request.Query["pcId"] is not [string id] ||
            catalog.Find(id) is not { } computer)
        {
            context.Items[typeof(RelayOutcome)] = RelayOutcome.InvalidComputer;
            return Deny(Response.BadRequest("Select a configured computer."));
        }

        try
        {
            using DesktopSessions.Lease lease = await sessions.ConnectAsync(context.User, context.RequestAborted);
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(
                context.RequestAborted, lifetime.ApplicationStopping, lease.Disconnected);
            if (lease.Disconnected.IsCancellationRequested)
            {
                return Deny(Response.Unauthorized("Please sign in again."));
            }

            if (stop.IsCancellationRequested)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            // Even a failed upgrade must leave the selected PC untouched.
            using WebSocket browser = await context.WebSockets.AcceptWebSocketAsync(SubProtocol);
            context.Items[typeof(RelayOutcome)] = await transport.RunAsync(browser, computer, stop.Token);
            return Results.Empty;
        }
        catch (UnauthorizedAccessException) when (!context.Response.HasStarted)
        {
            return Deny(Response.Unauthorized("Please sign in again."));
        }

        static IResult Deny(Response error) => Results.Json(error, statusCode: error.StatusCode);
    }

    private static bool IsTrustedOrigin(HttpRequest request, Uri configured)
    {
        return request.IsHttps && configured.Scheme == Uri.UriSchemeHttps &&
               request.Host.Host.Equals(configured.Host, StringComparison.OrdinalIgnoreCase) &&
               (request.Host.Port ?? 443) == configured.Port &&
               request.Headers.Origin is [string origin] &&
               origin.Equals(configured.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
    }
}
