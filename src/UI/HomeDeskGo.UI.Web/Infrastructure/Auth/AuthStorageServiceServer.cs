using Microsoft.Extensions.Caching.Hybrid;

namespace HomeDeskGo.UI.Web.Infrastructure.Auth;

public class AuthStorageServiceServer(IHttpContextAccessor httpContextAccessor, HybridCache cache)
    : IAuthStorageService
{
    public async Task ClearCacheAsync()
    {
        if (httpContextAccessor.HttpContext?.Response is null)
        {
            return;
        }

        HttpContext context = httpContextAccessor.HttpContext;
        AuthSessionCookies.Clear(context);

        // The request cookies still contain the old credentials after response-cookie deletion.
        context.Items[StorageConstants.Local.AuthToken] = null;
        context.Items[StorageConstants.Local.RefreshToken] = null;
        context.Items[StorageConstants.Local.Permissions] = new List<string>();
        context.Items[StorageConstants.Local.AuthTokenExpiryDate] = DateTime.UtcNow.AddMinutes(-1);
        context.Items[StorageConstants.Local.RefreshTokenExpiryDate] = DateTime.UtcNow.AddMinutes(-1);

        // Cookie text may be expired or forged. Only the authenticated principal can
        // select shared permission state; anonymous logout still clears local credentials.
        if (context.User.Identity is ClaimsIdentity { IsAuthenticated: true } identity &&
            LoginIdentity.FromClaims(identity.Claims) is { } login)
        {
            await cache.RemoveAsync(PermissionsKey(login));
        }
    }

    public async ValueTask<string?> GetCachedAuthTokenAsync()
    {
        if (httpContextAccessor.HttpContext?.Items.TryGetValue(StorageConstants.Local.AuthToken,
                out object? freshData) == true)
        {
            return freshData as string;
        }

        if (httpContextAccessor.HttpContext?.Request is null)
        {
            return await ValueTask.FromResult<string?>(null);
        }

        string? token = AuthSessionCookies.Read(httpContextAccessor.HttpContext.Request, StorageConstants.Local.AuthToken);
        if (string.IsNullOrEmpty(token))
        {
            return await ValueTask.FromResult<string?>(null);
        }

        return await ValueTask.FromResult(token);
    }

    public async ValueTask<string?> GetCachedRefreshTokenAsync()
    {
        if (httpContextAccessor.HttpContext?.Items.TryGetValue(StorageConstants.Local.RefreshToken,
                out object? freshData) == true)
        {
            return freshData as string;
        }

        if (httpContextAccessor.HttpContext?.Request is null)
        {
            return await ValueTask.FromResult<string?>(null);
        }

        string? token = AuthSessionCookies.Read(httpContextAccessor.HttpContext.Request, StorageConstants.Local.RefreshToken);
        if (string.IsNullOrEmpty(token))
        {
            return await ValueTask.FromResult<string?>(null);
        }

        return await ValueTask.FromResult(token);
    }

    public async ValueTask<ICollection<string>?> GetCachedPermissionsAsync()
    {
        if (httpContextAccessor.HttpContext?.Items.TryGetValue(StorageConstants.Local.Permissions,
                out object? freshPermissions) == true &&
            freshPermissions is List<string> permissionsFromTempHttpContextItem)
        {
            return permissionsFromTempHttpContextItem;
        }

        if (LoginIdentity.FromToken(await GetCachedAuthTokenAsync()) is { } login)
        {
            // An unverified cookie can select a lookup but must never populate a cache entry.
            return await cache.GetOrCreateAsync(PermissionsKey(login),
                _ => ValueTask.FromResult(new List<string>()),
                new HybridCacheEntryOptions
                {
                    Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite
                });
        }

        // Permissions come only from server-controlled state, never an unsigned browser cookie.
        return null;
    }

    private static string PermissionsKey(LoginIdentity login) =>
        $"{StorageConstants.Local.Permissions}:{login.Tenant.Length}:{login.Tenant}:{login.User}:{login.Session:N}";

    // Only the validated single-host identity can reload a missing display snapshot.
    // An explicitly cached empty permission list is a hit and must stay empty.
    internal ValueTask<List<string>> GetVerifiedPermissionsAsync(LoginIdentity login,
        Func<CancellationToken, ValueTask<List<string>>> reload, CancellationToken cancellationToken) =>
        cache.GetOrCreateAsync(PermissionsKey(login), reload, cancellationToken: cancellationToken);

    public async ValueTask CacheAuthTokens(TokenResponse tokenResponse)
    {
        if (httpContextAccessor.HttpContext?.Response is null)
        {
            return;
        }

        HttpContext httpContext = httpContextAccessor.HttpContext;
        httpContext.Items[StorageConstants.Local.AuthToken] = tokenResponse.Token;
        httpContext.Items[StorageConstants.Local.RefreshToken] = tokenResponse.RefreshToken;
        httpContext.Items[StorageConstants.Local.AuthTokenExpiryDate] = tokenResponse.TokenExpiryTime;
        httpContext.Items[StorageConstants.Local.RefreshTokenExpiryDate] = tokenResponse.RefreshTokenExpiryTime;
        httpContext.Items[StorageConstants.Local.Permissions] = tokenResponse.Permissions;

        if (!httpContext.Response.HasStarted)
        {
            AuthSessionCookies.Write(httpContext, tokenResponse);
        }

        if (LoginIdentity.FromToken(tokenResponse.Token) is { } login)
        {
            await cache.SetAsync(
                PermissionsKey(login),
                tokenResponse.Permissions,
                new HybridCacheEntryOptions { Expiration = tokenResponse.RefreshTokenExpiryTime - DateTime.UtcNow }
            );
        }
    }

    public async ValueTask<DateTime> GetAuthTokenExpiryDate()
    {
        if (httpContextAccessor.HttpContext?.Items.TryGetValue(StorageConstants.Local.AuthTokenExpiryDate,
                out object? freshData) == true
            && freshData is DateTime freshDataDateTime)
        {
            if (freshDataDateTime != default)
            {
                return freshDataDateTime;
            }
        }

        if (httpContextAccessor.HttpContext?.Request is null)
        {
            return DateTime.UtcNow.AddMinutes(-1);
        }

        string? authTokenExpiryDateString =
            AuthSessionCookies.Read(httpContextAccessor.HttpContext.Request, StorageConstants.Local.AuthTokenExpiryDate);

        if (long.TryParse(authTokenExpiryDateString, out long ticks) &&
            ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
        {
            return await ValueTask.FromResult(new DateTime(ticks, DateTimeKind.Utc));
        }

        // No cookie found, return expired time
        return DateTime.UtcNow.AddMinutes(-1);
    }

    public async ValueTask<DateTime> GetRefreshTokenExpiryDate()
    {
        if (httpContextAccessor.HttpContext?.Items.TryGetValue(StorageConstants.Local.RefreshTokenExpiryDate,
                out object? freshData) == true
            && freshData is DateTime freshDataDateTime)
        {
            if (freshDataDateTime != default)
            {
                return freshDataDateTime;
            }
        }

        if (httpContextAccessor.HttpContext?.Request is null)
        {
            return DateTime.UtcNow.AddMinutes(-1);
        }

        string? refreshTokenExpiryDateString =
            AuthSessionCookies.Read(httpContextAccessor.HttpContext.Request, StorageConstants.Local.RefreshTokenExpiryDate);

        if (long.TryParse(refreshTokenExpiryDateString, out long ticks) &&
            ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
        {
            return await ValueTask.FromResult(new DateTime(ticks, DateTimeKind.Utc));
        }

        // No cookie found, return expired time
        return DateTime.UtcNow.AddMinutes(-1);
    }
}
