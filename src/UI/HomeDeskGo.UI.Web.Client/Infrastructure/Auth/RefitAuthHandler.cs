using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.Contracts.Common.Models;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

public class RefitAuthHandler(
    IAuthStorageService localStorage,
    IAuthenticationService authenticationService,
    ILogger<RefitAuthHandler> logger) : DelegatingHandler
{
    // Public endpoints that must NOT trigger a refresh or require an auth token
    private static readonly string[] PublicPaths =
    [
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.Tokens}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.ExternalAuth}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.AppInfo}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.Users}/{RouteSegment.ForgotPassword}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.Users}/{RouteSegment.ResetPassword}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.Tokens}/{RouteSegment.Refresh}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.ExternalAuth}/{RouteSegment.Google}",
        $"/{ApiRoutes.ApiPrefix}/{ApiRoutes.Tokens}/{RouteSegment.Logout}",
        "/login"
    ];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        string path = request.RequestUri?.AbsolutePath ?? request.RequestUri?.OriginalString ?? string.Empty;
        bool isPublicPath = IsPublicPath(path);

        string? accessToken = await localStorage.GetCachedAuthTokenAsync();
        if (!isPublicPath && string.IsNullOrWhiteSpace(accessToken))
        {
            // A shared browser cookie alone might belong to another tab's login.
            return LoginChanged(request);
        }

        if (!isPublicPath && !string.IsNullOrEmpty(accessToken) && AuthTokenService.NeedsRefresh(accessToken))
        {
            try
            {
                await authenticationService.RefreshAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Token refresh failed before request");
            }

            string? refreshed = await localStorage.GetCachedAuthTokenAsync();
            if (refreshed != accessToken && !LoginIdentity.SameLogin(accessToken, refreshed))
                return LoginChanged(request);
            accessToken = refreshed;
        }

        // Inject token if available
        if (!string.IsNullOrEmpty(accessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        // Send request
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);

        // A failed mutation may already have changed state (including an MFA attempt).
        bool safeRead = (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head) && request.Content is null;
        if (response.StatusCode == HttpStatusCode.Unauthorized && !isPublicPath && safeRead)
        {
            string? rejectedToken = accessToken;
            try
            {
                if (await authenticationService.RefreshAsync())
                {
                    accessToken = await localStorage.GetCachedAuthTokenAsync();
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Token refresh failed after 401");
            }

            // Retry only when another call or this refresh produced a different token.
            if (accessToken != rejectedToken && LoginIdentity.SameLogin(rejectedToken, accessToken))
            {
                using HttpRequestMessage retryRequest = CloneRead(request);
                retryRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                response.Dispose();
                response = await base.SendAsync(retryRequest, cancellationToken);
            }
        }

        return response;
    }

    private static bool IsPublicPath(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return PublicPaths.Contains(path.TrimEnd('/'), StringComparer.OrdinalIgnoreCase);
    }

    private static HttpResponseMessage LoginChanged(HttpRequestMessage request) =>
        new(HttpStatusCode.PreconditionFailed)
        {
            RequestMessage = request,
            Content = JsonContent.Create(Response.CustomError(LoginIdentity.ChangedMessage, (int)HttpStatusCode.PreconditionFailed))
        };

    private static HttpRequestMessage CloneRead(HttpRequestMessage request)
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy
        };

        foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        foreach (KeyValuePair<string, object?> option in request.Options)
        {
            clone.Options.TryAdd(option.Key, option.Value);
        }

        return clone;
    }
}
