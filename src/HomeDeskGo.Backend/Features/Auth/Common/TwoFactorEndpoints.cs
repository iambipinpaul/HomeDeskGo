using System.Security.Claims;
using HomeDeskGo.Backend.Web;
using HomeDeskGo.Contracts.Common.Models;
using HomeDeskGo.Contracts.Common;

namespace HomeDeskGo.Backend.Features.Auth.Common;

public static class TwoFactorEndpoints
{
    public static RouteGroupBuilder MapTwoFactorGroup(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapProtectedAuthGroup(ApiRoutes.TwoFactor);

    internal static RouteGroupBuilder MapProtectedAuthGroup(this IEndpointRouteBuilder endpoints, string prefix)
    {
        RouteGroupBuilder group = endpoints.MapGroup(prefix)
            .AddFluentValidationFilter()
            .RequireRateLimiting("authentication");
        group.AddEndpointFilter(async (invocation, next) =>
        {
            HttpContext context = invocation.HttpContext;
            context.Response.Headers.CacheControl = "no-store";
            // Non-simple header and exact origin protect cookie-authenticated JSON operations.
            if (HttpMethods.IsPost(context.Request.Method) && !IsSafeRequest(context))
            {
                return Results.Json(Response.Forbidden("Invalid request origin."), statusCode: 403);
            }
            return await next(invocation);
        });
        return group;
    }

    public static bool IsSafeRequest(HttpContext context)
    {
        if (context.Request.Headers["X-Krafter-Mfa"] != "1")
        {
            return false;
        }
        string origin = context.Request.Headers.Origin.ToString();
        return string.IsNullOrEmpty(origin) || string.Equals(origin,
            $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase);
    }

    public static string UserId(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
}
