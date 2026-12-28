using System.Security.Cryptography;
using HomeDeskGo.Contracts.Common;

namespace HomeDeskGo.UI.Web.Infrastructure.Hosting;

public static class BrowserSecurityHeaders
{
    private static readonly object NonceKey = new();

    public static string? GetImportMapNonce(HttpContext? context)
    {
        if (context is null) return null;
        return (string)(context.Items[NonceKey] ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    public static IApplicationBuilder UseBrowserSecurityHeaders(this IApplicationBuilder app)
    {
        AppUrls urls = app.ApplicationServices.GetRequiredService<AppUrls>();
        return app.Use((context, next) =>
        {
            // By this point in the response, App has rendered its per-document import map.
            context.Response.OnStarting(() =>
            {
                Apply(context, urls);
                return Task.CompletedTask;
            });
            return next(context);
        });
    }

    private static void Apply(HttpContext context, AppUrls urls)
    {
        IHeaderDictionary headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        PathString path = context.Request.Path;
        bool desktop = path.StartsWithSegments("/desktop");
        bool viewer = path.StartsWithSegments("/remote-desktop") || path.StartsWithSegments("/vendor/freerdp");
        if (desktop || viewer)
        {
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Embedder-Policy"] = "require-corp";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
        }

        string? nonce = context.Items[NonceKey] as string;
        if (nonce is not null || desktop || path == "/") headers.CacheControl = "no-store";
        if (nonce is null && !viewer && !desktop) return;

        headers["Referrer-Policy"] = "no-referrer";
        headers.XFrameOptions = viewer ? "SAMEORIGIN" : "DENY";

        // Some browsers require an explicit WebSocket source for SignalR and the RDP relay.
        string? tenant = urls.GetUiTenantIdentifier(context.Request.Host.Host);
        Uri origin = urls.GetTenantUiUri(tenant);
        string socketScheme = origin.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        string importMap = nonce is null ? "" : $" 'nonce-{nonce}'";

        // Only the desktop embeds a frame. Only the same-origin FreeRDP viewer may be embedded.
        headers.ContentSecurityPolicy =
            "default-src 'self'; base-uri 'self'; object-src 'none'; form-action 'self'; " +
            $"frame-ancestors {(viewer ? "'self'" : "'none'")}; frame-src {(desktop ? "'self'" : "'none'")}; " +
            $"script-src 'self' 'wasm-unsafe-eval'{importMap}; script-src-attr 'none'; worker-src 'self'; " +
            $"connect-src 'self' {socketScheme}://{origin.Authority}; img-src 'self' data: blob:; " +
            "style-src 'self' 'unsafe-inline'; font-src 'self' data:;";
    }
}
