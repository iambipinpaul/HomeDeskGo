using HomeDeskGo.Aspire.ServiceDefaults;
using HomeDeskGo.Backend.Features.Auth.Common;
using HomeDeskGo.Backend.Features.RemoteDesktop;
using HomeDeskGo.Backend.Migrator;
using HomeDeskGo.Backend.Web.Configuration;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common;
using HomeDeskGo.UI.Web.Components;
using HomeDeskGo.UI.Web.Infrastructure.Auth;
using HomeDeskGo.UI.Web.Infrastructure.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;

// Home installs run the same migration host as Aspire. The default command
// remains web-only for deployments that run migrations separately.
const string homeStateDirectory = "/home/app/.homedeskgo";
bool home = args is ["home"];
if (home || args is ["migrate"])
{
    int result = await MigrationHost.MigrateAsync([], home
        ? (db, token) => LocalPortalSetup.CheckMfaKeyRingAsync(db, homeStateDirectory, token)
        : null);
    if (result != 0 || !home)
        return result;
}

WebApplicationBuilder builder = WebApplication.CreateBuilder(home ? [] : args);
if (home)
    LocalPortalSetup.Configure(builder.Configuration, homeStateDirectory);

// Aspire observability + health checks
builder.AddServiceDefaults();

// ── Backend services (in-process) ──────────────────────────────────────────────
// Registers DB, Identity/auth, persistence, jobs, SignalR, swagger, validation, routes
builder.AddBackendServices();
builder.Services.AddDesktopRelay();

// ── Single-host JWT event overrides ────────────────────────────────────────────
// AddBackendServices() configures JWT for API-only mode (throws exceptions on challenge/forbidden).
// Override events with BlazorJwtBearerEvents for cookie-reading, token refresh, and login redirects.
builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.Events = new BlazorJwtBearerEvents(BlazorHostingMode.SingleHost, async context =>
        context.Principal is not null &&
        await context.HttpContext.RequestServices
            .GetRequiredService<SessionValidator>().ValidateAsync(context.Principal, context.HttpContext.RequestAborted));
});

builder.Services.AddUiHostServices(builder.Configuration, BlazorHostingMode.SingleHost);

// ── Build ──────────────────────────────────────────────────────────────────────
WebApplication app = builder.Build();

// ── Middleware pipeline (unified) ──────────────────────────────────────────────
app.UseForwardedHeaders();
if (home)
    app.Use(LocalPortalSetup.RequireHttpsOrLoopback);

// The viewer and its workers can short-circuit routing as static assets.
app.UseBrowserSecurityHeaders();
app.UseRouting();
app.UseMiddleware<PasskeyBrowserMiddleware>();
app.UseResponseCompression();
app.MapDefaultEndpoints();
app.MapUiUrlConfiguration();
app.UseSwaggerConfiguration();
if (!home)
    app.UseHttpsRedirection();

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", true);
    app.UseHsts();
}

// Backend middleware (exception handling, multi-tenancy, auth)
app.UseWebSockets();
app.UseDesktopRelayAudit();
app.UseBackendMiddleware(builder.Configuration);

// Intercept auth responses (login, refresh, external-auth) to set HttpOnly cookies
app.UseMiddleware<AuthCookieMiddleware>();

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.MapStaticAssets().ShortCircuit();
app.UseAntiforgery();

// ── Backend API routes (in-process) ────────────────────────────────────────────
app.MapBackendEndpoints();
app.MapDesktopRelay();

// ── Blazor ─────────────────────────────────────────────────────────────────────
app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(
        typeof(HomeDeskGo.UI.Web.Client._Imports).Assembly);

// BFF-only endpoints(cookie/token management for prerendered components)
// Login, refresh, and external auth are handled by backend routes (MapDiscoveredRoutes).
// Only cookie-specific endpoints (get current token, logout) need BFF mapping.
app.MapClientSessionEndpoints();
app.MapGoogleOAuthEndpoints();

app.Run();
return 0;
