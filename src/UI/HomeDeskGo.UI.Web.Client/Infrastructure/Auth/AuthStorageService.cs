using HomeDeskGo.Contracts.Contracts.Auth;

namespace HomeDeskGo.UI.Web.Client.Infrastructure.Auth;

// One WebAssembly application per tab. After navigation, synchronize with the
// same-origin HttpOnly cookies instead of writing tokens to browser storage.
public sealed class AuthStorageService : IAuthStorageService
{
    private TokenResponse? _current;

    public Task ClearCacheAsync()
    {
        _current = null;
        return Task.CompletedTask;
    }

    public ValueTask CacheAuthTokens(TokenResponse tokenResponse)
    {
        _current = tokenResponse;
        return ValueTask.CompletedTask;
    }

    public ValueTask<string?> GetCachedAuthTokenAsync() => new(_current?.Token);
    public ValueTask<string?> GetCachedRefreshTokenAsync() => new(_current?.RefreshToken);
    public ValueTask<ICollection<string>?> GetCachedPermissionsAsync() => new(_current?.Permissions);
    public ValueTask<DateTime> GetAuthTokenExpiryDate() => new(_current?.TokenExpiryTime ?? DateTime.MinValue);
    public ValueTask<DateTime> GetRefreshTokenExpiryDate() => new(_current?.RefreshTokenExpiryTime ?? DateTime.MinValue);
}
